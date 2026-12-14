using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Application.Features.Returns.RecordRefund;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.SettleRefund;

public class SettleRefund_Command : IRequest<Result<SettleRefund_Response>>
{
    public Guid RefundReservationId { get; set; }
    public PaymentMode RefundMode { get; set; }

    /// <summary>
    /// Optional confirmation of the amount being paid out. Null = the reservation's
    /// ReservedAmount. Any other value is rejected (C4 P0-4).
    /// </summary>
    public decimal? RefundAmount { get; set; }

    /// <summary>Required for UPI refunds only.</summary>
    public string? ReferenceNumber { get; set; }
}

public class SettleRefund_Response
{
    public Guid RefundTransactionId { get; set; }
    public Guid RefundReservationId { get; set; }
    public Guid SaleReturnId { get; set; }
    public PaymentMode RefundMode { get; set; }
    public decimal RefundAmount { get; set; }
    public string? ReferenceNumber { get; set; }
    public DateTime RefundedAt { get; set; }
    public ReturnStatus UpdatedStatus { get; set; }
}

public class SettleRefund_Validator : AbstractValidator<SettleRefund_Command>
{
    public SettleRefund_Validator()
    {
        RuleFor(x => x.RefundReservationId).NotEmpty();
        RuleFor(x => x.RefundMode)
            .Must(m => m == PaymentMode.Cash || m == PaymentMode.UPI || m == PaymentMode.StoreCredit)
            .WithMessage("Refund mode must be Cash, UPI, or StoreCredit.");
        RuleFor(x => x.RefundAmount)
            .GreaterThan(0).When(x => x.RefundAmount.HasValue);
        RuleFor(x => x.ReferenceNumber)
            .NotEmpty()
            .WithMessage("Reference number is required for UPI refunds.")
            .When(x => x.RefundMode == PaymentMode.UPI);
        RuleFor(x => x.ReferenceNumber)
            .MaximumLength(200)
            .When(x => x.ReferenceNumber != null);
    }
}

public class SettleRefund_Handler : IRequestHandler<SettleRefund_Command, Result<SettleRefund_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IMediator _mediator;
    private readonly IRefundReservationAttemptTracker _attemptTracker;

    public SettleRefund_Handler(
        IAppDbContext context,
        ITenantContext tenantContext,
        ICurrentUserContext currentUserContext,
        IMediator mediator,
        IRefundReservationAttemptTracker attemptTracker)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
        _mediator = mediator;
        _attemptTracker = attemptTracker;
    }

    public async Task<Result<SettleRefund_Response>> Handle(
        SettleRefund_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId   = _currentUserContext.UserId;

        // C4 Phase B - explicit transaction so the reservation transition and the
        // RecordRefund dispatch commit together. If RecordRefund fails, the
        // transition rolls back and the reservation stays Pending/Unknown.
        // Matches CompleteSale_Handler / ProcessReturn_Handler transaction shape:
        // join an existing transaction if one is already open (e.g. tests).
        await using var transaction = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // 1. Sweep stale Pending -> Unknown before reading. Lazy sweep, no scheduler.
        //    Runs on its own independent connection (see
        //    IRefundReservationAttemptTracker.SweepStaleAttemptsAsync) so its
        //    effect commits immediately and cannot be undone by anything that
        //    happens later in this call, including the failure returns below.
        await RefundReservationSweeper.SweepAsync(_attemptTracker, tenantId, cancellationToken);

        // 2. Load the reservation (AsNoTracking - the actual write happens via
        //    ExecuteUpdateAsync below, so nothing should be tracked here).
        var reservation = await _context.RefundReservations
            .AsNoTracking()
            .Include(r => r.SaleReturnItem)
            .FirstOrDefaultAsync(r => r.Id == request.RefundReservationId
                                  && r.TenantId == tenantId,
                                cancellationToken);

        if (reservation is null)
            return Result<SettleRefund_Response>.Failure("Refund reservation not found.");

        // 3. Cashier settlement is permitted only for Pending reservations.
        //    Unknown reservations require the manager-only resolution endpoint.
        if (reservation.State == RefundReservationState.Unknown)
            return Result<SettleRefund_Response>.Failure(
                "Unknown reservations must be resolved by a manager.");

        if (reservation.State == RefundReservationState.Settled)
            return Result<SettleRefund_Response>.Failure("Reservation is already settled.");

        if (reservation.State == RefundReservationState.Failed || reservation.State == RefundReservationState.Cancelled)
            return Result<SettleRefund_Response>.Failure(
                $"Cannot settle a reservation in state {reservation.State}. " +
                "Terminal states Settled, Failed, and Cancelled are immutable.");

        if (reservation.State != RefundReservationState.Pending)
            return Result<SettleRefund_Response>.Failure(
                $"Cannot settle a reservation in state {reservation.State}. Only Pending reservations can be settled here.");

        // 3b. C4 P0-4: the settled amount is the reservation's immutable ReservedAmount.
        //     A caller-supplied amount is accepted only if it equals it exactly; checked
        //     BEFORE any state change so a rejected request leaves no transition behind,
        //     even when this handler joined an outer transaction.
        if (request.RefundAmount.HasValue && request.RefundAmount.Value != reservation.ReservedAmount)
            return Result<SettleRefund_Response>.Failure(
                $"Refund amount {request.RefundAmount.Value:F2} must equal the reserved amount " +
                $"{reservation.ReservedAmount:F2} for this line.");

        // 4. C4 P0-C correction: durably mark that a settlement attempt is
        //    starting, on a connection independent of this handler's own (or an
        //    ambient caller's) transaction - see IRefundReservationAttemptTracker.
        //    Every return path below this point, clean or otherwise, must leave
        //    this cleared again except a genuine crash, which is exactly the
        //    case the sweep needs to be able to detect.
        var now = DateTime.UtcNow;
        var attemptClaimed = await _attemptTracker.MarkAttemptStartedAsync(
            request.RefundReservationId, now, cancellationToken);

        if (!attemptClaimed)
            return Result<SettleRefund_Response>.Failure(
                "Refund reservation is already being settled or is no longer Pending.");

        // 5. Transition to Settled via ExecuteUpdateAsync. Rows affected must be
        //    exactly 1; on 0, another actor won the race (settle-vs-sweep or
        //    settle-vs-settle). Re-read and act on the current state. See
        //    ADR 002 section 6 - handler contract: rowsAffected == 1.
        var rowsAffected = await _context.RefundReservations
            .Where(r => r.Id == request.RefundReservationId
                     && r.TenantId == tenantId
                     && r.State == RefundReservationState.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.State, RefundReservationState.Settled)
                .SetProperty(r => r.ResolvedAt, now)
                .SetProperty(r => r.ResolvedByUserId, userId),
                cancellationToken);

        if (rowsAffected != 1)
        {
            // Lost the race or reservation was already terminal between read and
            // write. A clean, definitive outcome - nothing from this attempt is
            // persisted, so clear the marker before surfacing the actual state.
            //
            // C4 P0-C recovery correction (24 Nov 2026): if this handler owns its
            // transaction, roll it back explicitly BEFORE calling ClearAttemptAsync.
            // ClearAttemptAsync opens its own independent connection and writes to
            // this same row; while our own transaction is still open, Postgres would
            // make that independent connection block on our own (uncommitted) lock -
            // and since we are the ones awaiting it, nothing would ever release that
            // lock until the independent connection's command times out. Rolling
            // back first (when we own the transaction) releases the lock before we
            // touch the row from the other connection. When we do NOT own the
            // transaction (this handler was invoked inside a caller's own, e.g.
            // SettleReturnRefunds_Handler), we cannot roll back someone else's
            // transaction here - so we skip the direct clear entirely and let the
            // now-independent sweep pick up the stale marker once it ages past the
            // threshold, which is the safe, conservative outcome.
            // C4 P0-C correction (24 Nov 2026, reviewer-directed reorder):
            // read the reservation's CURRENT state before rolling back, while
            // our own transaction (if we own one) is still active - not after.
            // Querying _context immediately after RollbackAsync() risked running
            // against a DbContext/connection whose explicit transaction had just
            // been ended but whose IDbContextTransaction wrapper (declared
            // `await using` at the top of this method, so it lives until Handle()
            // returns) was not yet disposed. Reading first, before any rollback
            // happens, avoids that window entirely - the read happens against the
            // same transaction/connection state the ExecuteUpdateAsync above used,
            // with no state change from this handler in between.
            var current = await _context.RefundReservations
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(r => r.Id == request.RefundReservationId && r.TenantId == tenantId)
                .Select(r => (RefundReservationState?)r.State)
                .FirstOrDefaultAsync(cancellationToken);

            // Lost the race or reservation was already terminal between read and
            // write. A clean, definitive outcome - nothing from this attempt is
            // persisted, so clear the marker before surfacing the actual state.
            //
            // C4 P0-C recovery correction (24 Nov 2026): if this handler owns its
            // transaction, roll it back explicitly BEFORE calling ClearAttemptAsync.
            // ClearAttemptAsync opens its own independent connection and writes to
            // this same row; while our own transaction is still open, Postgres would
            // make that independent connection block on our own (uncommitted) lock -
            // and since we are the ones awaiting it, nothing would ever release that
            // lock until the independent connection's command times out. Rolling
            // back first (when we own the transaction) releases the lock before we
            // touch the row from the other connection. When we do NOT own the
            // transaction (this handler was invoked inside a caller's own, e.g.
            // SettleReturnRefunds_Handler), we cannot roll back someone else's
            // transaction here - so we skip the direct clear entirely and let the
            // now-independent sweep pick up the stale marker once it ages past the
            // threshold, which is the safe, conservative outcome.
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                await _attemptTracker.ClearAttemptAsync(request.RefundReservationId, now, cancellationToken);
            }

            if (current is null)
                return Result<SettleRefund_Response>.Failure(
                    "Refund reservation no longer exists.");

            return Result<SettleRefund_Response>.Failure(
                $"Could not settle reservation: current state is {current}. " +
                "The reservation may have been settled or swept by a concurrent operation.");
        }

        // 6. Record the refund row via the existing RecordRefund handler. Passing
        //    RefundReservationId switches RecordRefund to per-reservation mode
        //    (guard + FK assignment + status aggregation).
        var amount = reservation.ReservedAmount;
        var refundResult = await _mediator.Send(
            new RecordRefund_Command
            {
                SaleReturnId        = reservation.SaleReturnItem.SaleReturnId,
                RefundReservationId = request.RefundReservationId,
                RefundMode          = request.RefundMode,
                RefundAmount        = amount,
                ReferenceNumber     = request.ReferenceNumber
            },
            cancellationToken);

        if (!refundResult.IsSuccess)
        {
            // Clean failure. The ExecuteUpdateAsync above already transitioned
            // this row to Settled inside our own (still open, uncommitted)
            // transaction - that row is locked until we commit or roll back.
            //
            // C4 P0-C recovery correction (24 Nov 2026): this is the exact
            // deadlock the 24 Nov walkthrough hit (INV/26-27/0006). The old code
            // called the independent-connection ClearAttemptAsync here BEFORE
            // rolling back, so that connection blocked on the lock our own,
            // still-open transaction held on this very row - and since we were
            // the ones awaiting it, the lock was never going to be released
            // until it returned. Eventually Npgsql's command timeout fired.
            //
            // Fix: when we own the transaction, roll it back explicitly first -
            // that releases the lock - then clear the marker on the now-free
            // row. When we do not own the transaction (nested inside a caller's,
            // e.g. SettleReturnRefunds_Handler), we cannot roll back someone
            // else's transaction here, so we skip the direct clear; the
            // caller's own rollback (once it decides this request failed) will
            // release the lock, and the now-independent sweep will durably flip
            // the stale marker to Unknown on its own once it ages past the
            // threshold - a safe, conservative outcome rather than an
            // unsynchronized clear against a lock we do not control.
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                await _attemptTracker.ClearAttemptAsync(request.RefundReservationId, now, cancellationToken);
            }
            return Result<SettleRefund_Response>.Failure(
                refundResult.Error ?? "Failed to record refund.");
        }

        var tx = refundResult.Data!;
        // Commit the reservation transition + refund record atomically, then
        // clear the marker. Clearing only after commit means the row's lock has
        // already been released by the time the independent-connection
        // ClearAttemptAsync touches it - no deadlock risk here.
        //
        // C4 P0-C recovery correction (24 Nov 2026): when we do NOT own the
        // transaction (nested inside SettleReturnRefunds_Handler, which commits
        // only after every line in the return succeeds), that outer transaction
        // is still open and still holds the lock on this row at this point -
        // clearing here would hit the exact same deadlock as the failure
        // branches above. So we only commit-and-clear when we own the
        // transaction; otherwise we leave the marker in place and skip the
        // clear. That is harmless: the row is now terminal (Settled), and the
        // sweep's own WHERE clause only ever matches State = Pending, so a
        // stray SettlementAttemptedAt on an already-Settled row is never looked
        // at again. The outer caller commits once all lines are done.
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            await _attemptTracker.ClearAttemptAsync(request.RefundReservationId, now, cancellationToken);
        }

        return Result<SettleRefund_Response>.Success(new SettleRefund_Response
        {
            RefundTransactionId = tx.RefundTransactionId,
            RefundReservationId = request.RefundReservationId,
            SaleReturnId        = tx.SaleReturnId,
            RefundMode          = tx.RefundMode,
            RefundAmount        = tx.RefundAmount,
            ReferenceNumber     = tx.ReferenceNumber,
            RefundedAt          = tx.RefundedAt,
            UpdatedStatus       = tx.UpdatedStatus
        });
    }
}
