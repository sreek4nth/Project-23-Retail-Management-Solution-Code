using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.RecordRefund;

// ?? Input shape ???????????????????????????????????????????????????????????????

public class RecordRefund_Command : IRequest<Result<RecordRefund_Response>>
{
    public Guid SaleReturnId { get; set; }
    public PaymentMode RefundMode { get; set; }
    public decimal RefundAmount { get; set; }

    /// <summary>Required for UPI refunds only.</summary>
    public string? ReferenceNumber { get; set; }

    /// <summary>
    /// C4 Phase B - the reservation this refund settles. Null = legacy
    /// whole-return refund (Phase 5). See ADR 002 Amendment 1.
    /// </summary>
    public Guid? RefundReservationId { get; set; }
}

// ?? Response shape ????????????????????????????????????????????????????????????

public class RecordRefund_Response
{
    public Guid RefundTransactionId { get; set; }
    public Guid SaleReturnId { get; set; }
    public PaymentMode RefundMode { get; set; }
    public decimal RefundAmount { get; set; }
    public string? ReferenceNumber { get; set; }
    public DateTime RefundedAt { get; set; }
    public ReturnStatus UpdatedStatus { get; set; }
}

// ?? Validator ?????????????????????????????????????????????????????????????????

public class RecordRefund_Validator : AbstractValidator<RecordRefund_Command>
{
    public RecordRefund_Validator()
    {
        RuleFor(x => x.SaleReturnId).NotEmpty();
        RuleFor(x => x.RefundAmount).GreaterThan(0).WithMessage("Refund amount must be greater than zero.");

        RuleFor(x => x.RefundMode)
            .Must(m => m == PaymentMode.Cash || m == PaymentMode.UPI || m == PaymentMode.StoreCredit)
            .WithMessage("Refund mode must be Cash, UPI, or StoreCredit.");

        // UPI requires a reference number
        RuleFor(x => x.ReferenceNumber)
            .NotEmpty()
            .WithMessage("Reference number is required for UPI refunds.")
            .When(x => x.RefundMode == PaymentMode.UPI);

        RuleFor(x => x.ReferenceNumber)
            .MaximumLength(200)
            .When(x => x.ReferenceNumber != null);
    }
}

// ?? Handler ???????????????????????????????????????????????????????????????????

public class RecordRefund_Handler : IRequestHandler<RecordRefund_Command, Result<RecordRefund_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IStoreCreditService _storeCredit;

    public RecordRefund_Handler(
        IAppDbContext context,
        ITenantContext tenantContext,
        ICurrentUserContext currentUserContext,
        IStoreCreditService storeCredit)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
        _storeCredit = storeCredit;
    }

    public async Task<Result<RecordRefund_Response>> Handle(
        RecordRefund_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId   = _currentUserContext.UserId;

        // 1. Load SaleReturn with its existing RefundTransaction (if any)
        var saleReturn = await _context.SaleReturns
            .Include(r => r.RefundTransactions)
            .FirstOrDefaultAsync(r => r.Id == request.SaleReturnId
                                   && r.TenantId == tenantId,
                                 cancellationToken);

        if (saleReturn is null)
            return Result<RecordRefund_Response>.Failure("Return record not found.");

        // 2-3. C4 P0-3 / P0-4 guards.
        var alreadyRefunded = saleReturn.RefundTransactions.Sum(t => t.RefundAmount);

        if (request.RefundReservationId.HasValue)
        {
            // Per-reservation mode. Only reachable from SettleRefund_Handler /
            // ResolveUnknownRefund_Handler, AFTER they transitioned the reservation to
            // Settled inside the same transaction (the HTTP endpoint clears this field).
            var reservation = await _context.RefundReservations
                .AsNoTracking()
                .Where(r => r.Id == request.RefundReservationId.Value && r.TenantId == tenantId)
                .Select(r => new { r.State, r.ReservedAmount, r.SaleReturnItem.SaleReturnId })
                .FirstOrDefaultAsync(cancellationToken);

            if (reservation is null || reservation.SaleReturnId != saleReturn.Id)
                return Result<RecordRefund_Response>.Failure(
                    "Refund reservation does not belong to this return.");

            if (reservation.State != RefundReservationState.Settled)
                return Result<RecordRefund_Response>.Failure(
                    "A reservation refund can only be recorded as part of settlement.");

            var existingForReservation = await _context.RefundTransactions
                .IgnoreQueryFilters()
                .AnyAsync(t => t.TenantId == tenantId
                          && t.RefundReservationId == request.RefundReservationId.Value,
                        cancellationToken);
            if (existingForReservation)
                return Result<RecordRefund_Response>.Failure(
                    "A refund has already been recorded for this reservation. Duplicate refunds are not permitted.");

            // P0-4: the refund must equal the reservation's immutable ReservedAmount
            // (the allocated, tax/discount-inclusive entitlement of that line). Neither
            // more (over-settlement) nor less (silent short-payment that would still
            // mark the reservation Settled). Approved adjustments are out of scope here.
            if (request.RefundAmount != reservation.ReservedAmount)
                return Result<RecordRefund_Response>.Failure(
                    $"Refund amount {request.RefundAmount:F2} must equal the reserved amount " +
                    $"{reservation.ReservedAmount:F2} for this line.");
        }
        else
        {
            // Legacy whole-return mode: only for returns that have NO reservations
            // (pre-C4 Phase B returns). For C4 returns the cashier must settle each
            // reservation, otherwise the legacy refund would pay on top of them.
            var hasReservations = await _context.RefundReservations
                .IgnoreQueryFilters()
                .AnyAsync(r => r.TenantId == tenantId
                            && r.SaleReturnItem.SaleReturnId == saleReturn.Id,
                          cancellationToken);
            if (hasReservations)
                return Result<RecordRefund_Response>.Failure(
                    "This return has per-line refund reservations. Settle the return's reservations instead.",
                    "use_reservation_settlement");

            if (saleReturn.RefundTransactions.Count > 0)
                return Result<RecordRefund_Response>.Failure(
                    "A refund has already been recorded for this return. Duplicate refunds are not permitted.");

            // An exchange's returned value was already applied to the replacement item;
            // a cash/UPI/store-credit refund on top of it would pay the customer twice.
            var isExchange = await _context.ExchangeTransactions
                .AnyAsync(x => x.TenantId == tenantId && x.SaleReturnId == saleReturn.Id, cancellationToken);
            if (isExchange)
                return Result<RecordRefund_Response>.Failure(
                    "This return is an exchange; its value was applied to the replacement item and cannot also be refunded.");
        }

        // P0-4 aggregate bound: total refunds on the return never exceed its refundable amount.
        if (alreadyRefunded + request.RefundAmount > saleReturn.TotalRefundableAmount)
            return Result<RecordRefund_Response>.Failure(
                $"Refund amount {request.RefundAmount:F2} would bring total refunds to " +
                $"{alreadyRefunded + request.RefundAmount:F2}, above the return's refundable amount " +
                $"{saleReturn.TotalRefundableAmount:F2}.");

        // C4 P0-6: a cash refund is paid out of the processing user's open shift.
        // This handler is the single funnel for RefundTransaction rows (SettleRefund,
        // SettleReturnRefunds and ResolveUnknownRefund all call it), so the guard
        // covers every refund path.
        // W2 slice 2a: with shops, the refund is paid in the user's shift at the return's shop,
        // with Refund access there.
        var (postingScope, shiftError, shiftErrorCode) = await ShiftGuard.ResolveScopeForPostingAsync(
            _context, tenantId, userId, _currentUserContext.Role,
            isCash: request.RefundMode == PaymentMode.Cash,
            new[] { ShopCapability.Refund }, documentShopId: saleReturn.ShopId,
            cancellationToken);
        if (shiftError is not null)
            return Result<RecordRefund_Response>.Failure(shiftError, shiftErrorCode!);
        var shiftId = postingScope!.ShiftId;

        // 4. Create RefundTransaction
        // C4 P1-E: Cash and StoreCredit are confirmed the instant they're recorded
        // (cash is counted into hand; store credit issuance is our own atomic
        // ledger write - both fully within this system's control). UPI is NOT:
        // a reference number alone is not proof the customer received the money,
        // so it starts PendingConfirmation until a manager verifies it via
        // ConfirmUpiRefund_Handler. See RefundConfirmationStatus and ADR 002
        // P1-E note. This does not change when RefundReservation transitions to
        // Settled (Option A, owner decision 23 Nov 2026) - only this flag.
        var now = DateTime.UtcNow;
        var isUpi = request.RefundMode == PaymentMode.UPI;
        var refundTx = new RefundTransaction
        {
            TenantId          = tenantId,
            SaleReturnId      = saleReturn.Id,
            ShiftId           = shiftId,
            RefundReservationId = request.RefundReservationId,
            RefundMode        = request.RefundMode,
            RefundAmount      = request.RefundAmount,
            ReferenceNumber   = request.ReferenceNumber?.Trim(),
            ProcessedByUserId = userId,
            RefundedAt        = now,
            ConfirmationStatus = isUpi
                ? RefundConfirmationStatus.PendingConfirmation
                : RefundConfirmationStatus.Confirmed,
            ConfirmedAt       = isUpi ? null : now,
            ConfirmedByUserId = isUpi ? null : userId
        };
        _context.RefundTransactions.Add(refundTx);

        // C4 Phase D: store-credit refund issues a StoreCreditLedger row via the service.
        // Requires an identified customer (walk-ins cannot hold store credit).
        // See C4 ADR 004 Section 6.1.
        if (request.RefundMode == PaymentMode.StoreCredit)
        {
            var customerId = await _context.Sales
                .Where(s => s.Id == saleReturn.OriginalSaleId)
                .Select(s => s.CustomerId)
                .FirstOrDefaultAsync(cancellationToken);

            if (!customerId.HasValue)
                return Result<RecordRefund_Response>.Failure(
                    "Store-credit refund requires an identified customer. Walk-in sales cannot receive store credit.");

            await _storeCredit.IssueAsync(
                tenantId,
                customerId.Value,
                request.RefundAmount,
                "RefundTransaction",
                refundTx.Id,
                userId,
                cancellationToken);
        }

        // 5. Update SaleReturn status.
        //    - Per-reservation settlement (C4): set Completed only when every
        //      reservation on this return is terminal; otherwise leave the
        //      current state alone (more lines still pending).
        //    - Legacy whole-return refund: set Refunded (Phase 5 behavior).
        if (request.RefundReservationId.HasValue)
        {
            var anyNonTerminal = await _context.RefundReservations
                .IgnoreQueryFilters()
                .AnyAsync(r => r.TenantId == tenantId
                           && r.SaleReturnItem.SaleReturnId == saleReturn.Id
                           && r.State != RefundReservationState.Settled
                           && r.State != RefundReservationState.Failed
                           && r.State != RefundReservationState.Cancelled,
                         cancellationToken);
            if (!anyNonTerminal)
                saleReturn.Status = ReturnStatus.Completed;
        }
        else
        {
            saleReturn.Status = ReturnStatus.Refunded;
        }
        saleReturn.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return Result<RecordRefund_Response>.Success(new RecordRefund_Response
        {
            RefundTransactionId = refundTx.Id,
            SaleReturnId        = saleReturn.Id,
            RefundMode          = refundTx.RefundMode,
            RefundAmount        = refundTx.RefundAmount,
            ReferenceNumber     = refundTx.ReferenceNumber,
            RefundedAt          = refundTx.RefundedAt,
            UpdatedStatus       = saleReturn.Status
        });
    }
}
