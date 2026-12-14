using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.ConfirmUpiRefund;

/// <summary>
/// C4 P1-E: a manager verifies (outside this system - in the bank/UPI app) that a
/// PendingConfirmation UPI RefundTransaction actually reached the customer, and
/// records that verification here. Does NOT touch RefundReservation.State (Option A,
/// owner decision 23 Nov 2026) - the reservation already transitioned to Settled when
/// the refund was recorded; this only updates whether the money is confirmed to have
/// actually moved. A FailedConfirmation transaction is terminal: per ADR 002's existing
/// "no reopening terminal rows" principle, a genuine re-attempt requires a new
/// SaleReturnItem line, not a retry of this transaction.
/// </summary>
public class ConfirmUpiRefund_Command : IRequest<Result<ConfirmUpiRefund_Response>>
{
    public Guid RefundTransactionId { get; set; }

    /// <summary>Confirmed (verified received) or FailedConfirmation (verified NOT received). PendingConfirmation is not a valid target.</summary>
    public RefundConfirmationStatus TargetStatus { get; set; }

    /// <summary>Mandatory audit note - e.g. "UPI app shows credit, ref matches" or "customer confirms nothing received after 3 days, bank shows no debit".</summary>
    public string Note { get; set; } = string.Empty;
}

public class ConfirmUpiRefund_Response
{
    public Guid RefundTransactionId { get; set; }
    public RefundConfirmationStatus ConfirmationStatus { get; set; }
    public DateTime ConfirmedAt { get; set; }
    public Guid ConfirmedByUserId { get; set; }
}

public class ConfirmUpiRefund_Validator : AbstractValidator<ConfirmUpiRefund_Command>
{
    public ConfirmUpiRefund_Validator()
    {
        RuleFor(x => x.RefundTransactionId).NotEmpty();
        RuleFor(x => x.TargetStatus)
            .Must(s => s == RefundConfirmationStatus.Confirmed || s == RefundConfirmationStatus.FailedConfirmation)
            .WithMessage("TargetStatus must be Confirmed or FailedConfirmation.");
        RuleFor(x => x.Note).NotEmpty().MaximumLength(500)
            .WithMessage("A verification note is required (what you checked, and what it showed).");
    }
}

public class ConfirmUpiRefund_Handler
    : IRequestHandler<ConfirmUpiRefund_Command, Result<ConfirmUpiRefund_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;

    public ConfirmUpiRefund_Handler(
        IAppDbContext context,
        ITenantContext tenantContext,
        ICurrentUserContext currentUserContext)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
    }

    public async Task<Result<ConfirmUpiRefund_Response>> Handle(
        ConfirmUpiRefund_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;
        var userId = _currentUserContext.UserId;

        var refundTx = await _context.RefundTransactions
            .FirstOrDefaultAsync(
                t => t.Id == request.RefundTransactionId && t.TenantId == tenantId,
                cancellationToken);

        if (refundTx is null)
            return Result<ConfirmUpiRefund_Response>.Failure("Refund transaction not found.");

        if (refundTx.RefundMode != PaymentMode.UPI)
            return Result<ConfirmUpiRefund_Response>.Failure(
                "Only UPI refunds go through confirmation. This refund was already recorded as Confirmed.");

        if (refundTx.ConfirmationStatus != RefundConfirmationStatus.PendingConfirmation)
            return Result<ConfirmUpiRefund_Response>.Failure(
                $"This refund's confirmation status is already {refundTx.ConfirmationStatus} and cannot be changed. " +
                "Confirmed and FailedConfirmation are terminal.");

        var now = DateTime.UtcNow;
        refundTx.ConfirmationStatus = request.TargetStatus;
        refundTx.ConfirmedAt = now;
        refundTx.ConfirmedByUserId = userId;
        refundTx.ConfirmationNote = request.Note.Trim();

        await _context.SaveChangesAsync(cancellationToken);

        return Result<ConfirmUpiRefund_Response>.Success(new ConfirmUpiRefund_Response
        {
            RefundTransactionId = refundTx.Id,
            ConfirmationStatus  = refundTx.ConfirmationStatus,
            ConfirmedAt         = now,
            ConfirmedByUserId   = userId
        });
    }
}
