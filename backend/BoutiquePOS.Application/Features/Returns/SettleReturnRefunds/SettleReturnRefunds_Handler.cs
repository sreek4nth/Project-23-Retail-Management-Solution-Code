using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Application.Features.Returns.SettleRefund;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.SettleReturnRefunds;

/// <summary>
/// C4 P0-3 counter workflow: pay out a whole return in one action by settling every
/// PENDING reservation on it, each for exactly its ReservedAmount, in one database
/// transaction (all lines settle or none do). Unknown reservations are deliberately
/// NOT settled here - whether money already left the till must be decided explicitly
/// via resolve-refund. No caller-supplied amount is accepted.
/// </summary>
public class SettleReturnRefunds_Command : IRequest<Result<SettleReturnRefunds_Response>>
{
    public Guid SaleReturnId { get; set; }
    public PaymentMode RefundMode { get; set; }
    public string? ReferenceNumber { get; set; }
}

public class SettleReturnRefunds_Response
{
    public Guid SaleReturnId { get; set; }
    public int SettledCount { get; set; }
    public decimal SettledAmount { get; set; }
    public int UnknownRemaining { get; set; }
    public ReturnStatus UpdatedStatus { get; set; }
    public List<SettleRefund_Response> Settlements { get; set; } = new();
}

public class SettleReturnRefunds_Validator : AbstractValidator<SettleReturnRefunds_Command>
{
    public SettleReturnRefunds_Validator()
    {
        RuleFor(x => x.SaleReturnId).NotEmpty();
        RuleFor(x => x.RefundMode)
            .Must(m => m == PaymentMode.Cash || m == PaymentMode.UPI || m == PaymentMode.StoreCredit)
            .WithMessage("Refund mode must be Cash, UPI, or StoreCredit.");
        RuleFor(x => x.ReferenceNumber).NotEmpty()
            .WithMessage("Reference number is required for UPI refunds.")
            .When(x => x.RefundMode == PaymentMode.UPI);
        RuleFor(x => x.ReferenceNumber).MaximumLength(200).When(x => x.ReferenceNumber != null);
    }
}

public class SettleReturnRefunds_Handler
    : IRequestHandler<SettleReturnRefunds_Command, Result<SettleReturnRefunds_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly IMediator _mediator;
    private readonly IRefundReservationAttemptTracker _attemptTracker;

    public SettleReturnRefunds_Handler(
        IAppDbContext context,
        ITenantContext tenant,
        IMediator mediator,
        IRefundReservationAttemptTracker attemptTracker)
    {
        _context = context; _tenant = tenant; _mediator = mediator; _attemptTracker = attemptTracker;
    }

    public async Task<Result<SettleReturnRefunds_Response>> Handle(
        SettleReturnRefunds_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        await using var transaction = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        await RefundReservationSweeper.SweepAsync(_attemptTracker, tenantId, cancellationToken);

        var exists = await _context.SaleReturns
            .AnyAsync(r => r.Id == request.SaleReturnId && r.TenantId == tenantId, cancellationToken);
        if (!exists)
            return Result<SettleReturnRefunds_Response>.Failure("Return record not found.");

        var reservations = await _context.RefundReservations
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.SaleReturnItem.SaleReturnId == request.SaleReturnId)
            .Select(r => new { r.Id, r.State, r.ReservedAt })
            .OrderBy(r => r.ReservedAt)
            .ToListAsync(cancellationToken);

        if (reservations.Count == 0)
            return Result<SettleReturnRefunds_Response>.Failure(
                "This return has no refund reservations to settle.");

        var pending = reservations.Where(r => r.State == RefundReservationState.Pending).ToList();
        var unknown = reservations.Count(r => r.State == RefundReservationState.Unknown);

        if (pending.Count == 0)
            return Result<SettleReturnRefunds_Response>.Failure(
                unknown > 0
                    ? $"{unknown} refund line(s) are in Unknown state and must be resolved by a manager."
                    : "All refund lines on this return are already settled or closed.");

        var settlements = new List<SettleRefund_Response>();
        foreach (var r in pending)
        {
            var result = await _mediator.Send(new SettleRefund_Command
            {
                RefundReservationId = r.Id,
                RefundMode          = request.RefundMode,
                ReferenceNumber     = request.ReferenceNumber,
            }, cancellationToken);

            if (!result.IsSuccess)
            {
                // Nothing is committed: the transaction (owned here, or the caller's)
                // rolls back every line already settled in this request.
                if (transaction is not null)
                    await transaction.RollbackAsync(cancellationToken);
                return Result<SettleReturnRefunds_Response>.Failure(
                    result.Error ?? "Failed to settle a refund line. No refunds were recorded.");
            }
            settlements.Add(result.Data!);
        }

        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        return Result<SettleReturnRefunds_Response>.Success(new SettleReturnRefunds_Response
        {
            SaleReturnId     = request.SaleReturnId,
            SettledCount     = settlements.Count,
            SettledAmount    = settlements.Sum(s => s.RefundAmount),
            UnknownRemaining = unknown,
            UpdatedStatus    = settlements.Last().UpdatedStatus,
            Settlements      = settlements,
        });
    }
}
