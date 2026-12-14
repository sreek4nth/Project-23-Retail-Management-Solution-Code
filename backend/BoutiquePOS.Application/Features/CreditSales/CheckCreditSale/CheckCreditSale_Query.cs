using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.CreditSales.CheckCreditSale;

/// <summary>
/// Read-only pre-flight check: can this customer put a given amount on credit?
/// Returns allow/block plus the numbers that justify the decision, so the UI can
/// display "you can spend up to X" without duplicating the computation.
/// Does NOT write. The authoritative check runs inside CompleteSale_Handler
/// under the account row FOR UPDATE (step 4b). See C4 ADR 004 D2, D4.
/// </summary>
public class CheckCreditSale_Query : IRequest<Result<CheckCreditSale_Response>>
{
    public Guid CustomerId { get; set; }
    public decimal CreditPortion { get; set; }
    public Guid? CreditApprovalTokenId { get; set; }
}

public class CheckCreditSale_Response
{
    public bool Allowed { get; set; }
    public string? Reason { get; set; }
    public bool CreditEnabled { get; set; }
    public decimal? ApprovedLimit { get; set; }
    public decimal CurrentExposure { get; set; }
    public decimal AvailableCredit { get; set; }
    public decimal ProposedCredit { get; set; }
}

public class CheckCreditSale_Handler
    : IRequestHandler<CheckCreditSale_Query, Result<CheckCreditSale_Response>>
{
    private readonly IAppDbContext _db;

    public CheckCreditSale_Handler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<Result<CheckCreditSale_Response>> Handle(
        CheckCreditSale_Query request, CancellationToken cancellationToken)
    {
        if (request.CreditPortion < 0m)
            return Result<CheckCreditSale_Response>.Failure(
                "Credit portion cannot be negative.");

        var customerExists = await _db.Customers
            .AnyAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (!customerExists)
            return Result<CheckCreditSale_Response>.Failure("Customer not found.");

        var approvedLimit = await _db.CreditLimitApprovals
            .Where(a => a.CustomerId == request.CustomerId
                     && a.State == CreditLimitApprovalState.Approved)
            .OrderByDescending(a => a.ApprovedAt)
            .Select(a => a.ApprovedAmount)
            .FirstOrDefaultAsync(cancellationToken);

        var creditEnabled = approvedLimit.HasValue && approvedLimit.Value > 0m;

        var exposure = await _db.CustomerLedgers
            .Where(l => l.CustomerId == request.CustomerId
                     && l.State == CustomerLedgerState.Posted)
            .SumAsync(l => (decimal?)l.AmountDelta, cancellationToken) ?? 0m;

        var available = (approvedLimit ?? 0m) - exposure;
        var response = new CheckCreditSale_Response
        {
            CreditEnabled = creditEnabled,
            ApprovedLimit = approvedLimit,
            CurrentExposure = exposure,
            AvailableCredit = available < 0m ? 0m : available,
            ProposedCredit = request.CreditPortion,
        };

        if (!creditEnabled)
        {
            response.Allowed = false;
            response.Reason = "Customer does not have an approved credit limit.";
            return Result<CheckCreditSale_Response>.Success(response);
        }

        if (request.CreditPortion <= 0m)
        {
            response.Allowed = true;
            return Result<CheckCreditSale_Response>.Success(response);
        }

        var projected = exposure + request.CreditPortion;
        if (projected <= approvedLimit!.Value)
        {
            response.Allowed = true;
            return Result<CheckCreditSale_Response>.Success(response);
        }

        if (request.CreditApprovalTokenId.HasValue)
        {
            var tokenValid = await _db.ApprovalTokens
                .AnyAsync(t => t.Id == request.CreditApprovalTokenId.Value
                            && t.Purpose == ApprovalPurpose.CreditLimitException
                            && t.ConsumedAt == null
                            && t.ExpiresAt > DateTime.UtcNow, cancellationToken);
            if (tokenValid)
            {
                response.Allowed = true;
                response.Reason = "Over limit, but a valid CreditLimitException token authorizes this sale.";
                return Result<CheckCreditSale_Response>.Success(response);
            }
            response.Allowed = false;
            response.Reason = "CreditLimitException token is missing, expired, wrong purpose, or already consumed.";
            return Result<CheckCreditSale_Response>.Success(response);
        }

        response.Allowed = false;
        response.Reason = $"Credit limit would be exceeded. Projected {projected:F2}, limit {approvedLimit!.Value:F2}.";
        return Result<CheckCreditSale_Response>.Success(response);
    }
}