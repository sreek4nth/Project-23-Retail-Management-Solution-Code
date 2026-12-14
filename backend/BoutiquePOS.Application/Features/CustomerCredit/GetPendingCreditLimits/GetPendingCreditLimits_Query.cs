using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.CustomerCredit.GetPendingCreditLimits;

/// <summary>
/// Returns all Pending credit-limit requests for the current tenant.
/// Used by the manager approval queue. Read-only.
/// </summary>
public class GetPendingCreditLimits_Query : IRequest<Result<List<GetPendingCreditLimits_Entry>>>
{
}

public class GetPendingCreditLimits_Entry
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public decimal RequestedAmount { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

public class GetPendingCreditLimits_Handler
    : IRequestHandler<GetPendingCreditLimits_Query, Result<List<GetPendingCreditLimits_Entry>>>
{
    private readonly IAppDbContext _db;

    public GetPendingCreditLimits_Handler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<Result<List<GetPendingCreditLimits_Entry>>> Handle(
        GetPendingCreditLimits_Query request, CancellationToken cancellationToken)
    {
        var pending = await _db.CreditLimitApprovals
            .Where(a => a.State == CreditLimitApprovalState.Pending)
            .OrderBy(a => a.RequestedAt)
            .Select(a => new GetPendingCreditLimits_Entry
            {
                Id = a.Id,
                CustomerId = a.CustomerId,
                CustomerName = a.Customer.Name,
                RequestedAmount = a.RequestedAmount,
                RequestedAt = a.RequestedAt,
                ExpiresAt = a.ExpiresAt,
            })
            .ToListAsync(cancellationToken);

        return Result<List<GetPendingCreditLimits_Entry>>.Success(pending);
    }
}