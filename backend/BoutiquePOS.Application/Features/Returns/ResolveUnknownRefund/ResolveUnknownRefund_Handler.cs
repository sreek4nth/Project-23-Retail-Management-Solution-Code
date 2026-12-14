using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Returns.RecordRefund;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund;

public class ResolveUnknownRefund_Command : IRequest<Result<ResolveUnknownRefund_Response>>
{
    public Guid RefundReservationId { get; set; }

    /// <summary>Settled or Failed. Cancelled uses the separate cancellation path.</summary>
    public RefundReservationState TargetState { get; set; }

    public string ResolutionReason { get; set; } = string.Empty;

    // Required when TargetState = Settled (a refund is recorded).
    // Ignored when TargetState = Failed (no refund row is created).
    public PaymentMode? RefundMode { get; set; }
    public decimal? RefundAmount { get; set; }
    public string? ReferenceNumber { get; set; }
}

public class ResolveUnknownRefund_Response
{
    public Guid RefundReservationId { get; set; }
    public RefundReservationState ResolvedState { get; set; }
    public DateTime ResolvedAt { get; set; }
    public Guid? RefundTransactionId { get; set; }
    public Guid SaleReturnId { get; set; }
    public ReturnStatus UpdatedSaleReturnStatus { get; set; }
}

public class ResolveUnknownRefund_Validator : AbstractValidator<ResolveUnknownRefund_Command>
{
    public ResolveUnknownRefund_Validator()
    {
        RuleFor(x => x.RefundReservationId).NotEmpty();
        RuleFor(x => x.TargetState)
            .Must(s => s == RefundReservationState.Settled || s == RefundReservationState.Failed)
            .WithMessage("TargetState must be Settled or Failed.");
        RuleFor(x => x.ResolutionReason)
            .NotEmpty().MaximumLength(500);
        RuleFor(x => x.RefundMode)
            .NotNull()
            .WithMessage("RefundMode is required when resolving to Settled.")
            .When(x => x.TargetState == RefundReservationState.Settled);
        RuleFor(x => x.RefundMode)
            .Must(m => m == PaymentMode.Cash || m == PaymentMode.UPI || m == PaymentMode.StoreCredit)
            .WithMessage("Refund mode must be Cash, UPI, or StoreCredit.")
            .When(x => x.RefundMode.HasValue);
        RuleFor(x => x.ReferenceNumber)
            .NotEmpty()
            .WithMessage("Reference number is required for UPI refunds.")
            .When(x => x.RefundMode == PaymentMode.UPI);
        RuleFor(x => x.ReferenceNumber).MaximumLength(200).When(x => x.ReferenceNumber != null);
        RuleFor(x => x.RefundAmount)
            .GreaterThan(0).When(x => x.RefundAmount.HasValue);
    }
}

public class ResolveUnknownRefund_Handler : IRequestHandler<ResolveUnknownRefund_Command, Result<ResolveUnknownRefund_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IMediator _mediator;
    private readonly IRefundReservationAttemptTracker _attemptTracker;
    private readonly IAuditLogService _auditLogService;

    public ResolveUnknownRefund_Handler(
        IAppDbContext context,
        ITenantContext tenantContext,
        ICurrentUserContext currentUserContext,
        IMediator mediator,
        IRefundReservationAttemptTracker attemptTracker,
        IAuditLogService auditLogService)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
        _mediator = mediator;
        _attemptTracker = attemptTracker;
        _auditLogService = auditLogService;
    }

    public async Task<Result<ResolveUnknownRefund_Response>> Handle(
        ResolveUnknownRefund_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId   = _currentUserContext.UserId;

        // C4 Phase B - explicit transaction so the reservation transition and
        // the optional RecordRefund dispatch commit atomically. See ADR 002
        // Amendment 2 - Settled implies a RefundTransaction exists.
        await using var transaction = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // 0. Lazy sweep: transition stale Pending -> Unknown before reading.
        await BoutiquePOS.Application.Features.Returns.Common.RefundReservationSweeper.SweepAsync(_attemptTracker, tenantId, cancellationToken);

        // 1. Load the reservation.
        var reservation = await _context.RefundReservations
            .AsNoTracking()
            .Include(r => r.SaleReturnItem)
            .FirstOrDefaultAsync(r => r.Id == request.RefundReservationId
                                  && r.TenantId == tenantId,
                                cancellationToken);

        if (reservation is null)
            return Result<ResolveUnknownRefund_Response>.Failure("Refund reservation not found.");

        // 2. Only Unknown can be resolved. Terminal states are immutable; Pending
        // has a different entry point (SettleRefund_Handler).
        if (reservation.State != RefundReservationState.Unknown)
            return Result<ResolveUnknownRefund_Response>.Failure(
                $"Reservation is in state {reservation.State}. Only Unknown reservations can be resolved.");

        // 2b. C4 P0-4: validate the settlement inputs BEFORE any state change.
        if (request.TargetState == RefundReservationState.Settled)
        {
            if (request.RefundMode is null)
                return Result<ResolveUnknownRefund_Response>.Failure(
                    "RefundMode is required when resolving to Settled.");
            if (request.RefundAmount.HasValue && request.RefundAmount.Value != reservation.ReservedAmount)
                return Result<ResolveUnknownRefund_Response>.Failure(
                    $"Refund amount {request.RefundAmount.Value:F2} must equal the reserved amount " +
                    $"{reservation.ReservedAmount:F2} for this line.");
        }

        // 3. Transition Unknown -> target state via ExecuteUpdateAsync with a
        //    rowsAffected == 1 contract (ADR 002 section 6).
        var now = DateTime.UtcNow;
        var target = request.TargetState;
        var rowsAffected = await _context.RefundReservations
            .Where(r => r.Id == request.RefundReservationId
                     && r.TenantId == tenantId
                     && r.State == RefundReservationState.Unknown)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.State, target)
                .SetProperty(r => r.ResolvedAt, now)
                .SetProperty(r => r.ResolvedByUserId, userId)
                .SetProperty(r => r.ResolutionReason, request.ResolutionReason),
                cancellationToken);

        if (rowsAffected != 1)
        {
            var current = await _context.RefundReservations
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(r => r.Id == request.RefundReservationId && r.TenantId == tenantId)
                .Select(r => (RefundReservationState?)r.State)
                .FirstOrDefaultAsync(cancellationToken);

            if (current is null)
                return Result<ResolveUnknownRefund_Response>.Failure(
                    "Refund reservation no longer exists.");

            return Result<ResolveUnknownRefund_Response>.Failure(
                $"Could not resolve reservation: current state is {current}.");
        }

        // 4. If target is Settled, record the RefundTransaction (Amendment 2).
        //    If Failed, no RefundTransaction is created.
        Guid? refundTxId = null;
        if (target == RefundReservationState.Settled)
        {
            if (request.RefundMode is null)
                return Result<ResolveUnknownRefund_Response>.Failure(
                    "RefundMode is required when resolving to Settled.");

            var refundResult = await _mediator.Send(
                new RecordRefund_Command
                {
                    SaleReturnId        = reservation.SaleReturnItem.SaleReturnId,
                    RefundReservationId = request.RefundReservationId,
                    RefundMode          = request.RefundMode.Value,
                    RefundAmount        = reservation.ReservedAmount,
                    ReferenceNumber     = request.ReferenceNumber
                },
                cancellationToken);

            if (!refundResult.IsSuccess)
                return Result<ResolveUnknownRefund_Response>.Failure(
                    refundResult.Error ?? "Failed to record refund.");

            refundTxId = refundResult.Data!.RefundTransactionId;
        }

        // 4b. C4 P0-C: audit the resolution outcome. Reached here only once the
        //     outcome is final and successful - for Settled, only after RecordRefund
        //     (dispatched above) has itself succeeded, since a failed refund must
        //     never leave an audit entry claiming the resolution succeeded; for
        //     Failed, no refund dispatch happens at all, so reaching this point means
        //     the Unknown -> Failed transition executed successfully via the
        //     ExecuteUpdateAsync above within the ambient transaction. LogInTransaction
        //     only stages the row (see IAuditLogService) - SaveChangesAsync persists it
        //     in the same ambient transaction as everything else, before that
        //     transaction (if we own it) commits below.
        var auditDescription = target == RefundReservationState.Settled
            ? $"Unknown refund reservation resolved to Settled. Reason: {request.ResolutionReason}. " +
              $"Refund mode {request.RefundMode}, amount {reservation.ReservedAmount:F2}" +
              (refundTxId.HasValue ? $", RefundTransactionId {refundTxId.Value}." : ".")
            : $"Unknown refund reservation resolved to Failed. Reason: {request.ResolutionReason}.";

        _auditLogService.LogInTransaction(
            AuditAction.RefundReservationResolved,
            "RefundReservation",
            auditDescription,
            request.RefundReservationId);

        await _context.SaveChangesAsync(cancellationToken);

        // 5. Commit (the settlement + refund record, or the Failed transition).
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        // 6. Load SaleReturn status for the response.
        var saleReturnStatus = await _context.SaleReturns
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(r => r.Id == reservation.SaleReturnItem.SaleReturnId)
            .Select(r => r.Status)
            .FirstOrDefaultAsync(cancellationToken);

        return Result<ResolveUnknownRefund_Response>.Success(new ResolveUnknownRefund_Response
        {
            RefundReservationId      = request.RefundReservationId,
            ResolvedState            = target,
            ResolvedAt               = now,
            RefundTransactionId      = refundTxId,
            SaleReturnId             = reservation.SaleReturnItem.SaleReturnId,
            UpdatedSaleReturnStatus  = saleReturnStatus
        });
    }
}
