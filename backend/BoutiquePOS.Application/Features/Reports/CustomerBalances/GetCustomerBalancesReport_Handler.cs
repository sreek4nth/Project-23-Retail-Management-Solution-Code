using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.CustomerBalances;

public class GetCustomerBalancesReport_Handler
    : IRequestHandler<GetCustomerBalancesReport_Query, Result<CustomerBalancesReportResponse>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetCustomerBalancesReport_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<CustomerBalancesReportResponse>> Handle(
        GetCustomerBalancesReport_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var now = DateTime.UtcNow;

        var customers = await _db.Customers
            .Where(c => c.TenantId == tenantId)
            .Select(c => new { c.Id, c.Name, c.MobileNumber })
            .ToListAsync(cancellationToken);
        var ids = customers.Select(c => c.Id).ToList();

        var ledger = await _db.CustomerLedgers
            .Where(l => l.TenantId == tenantId && ids.Contains(l.CustomerId))
            .Select(l => new LedgerRow { Id = l.Id, RefType = l.ReferenceType, CustomerId = l.CustomerId, State = l.State, Delta = l.AmountDelta, PostedAt = l.PostedAt })
            .ToListAsync(cancellationToken);

        var allocs = await _db.CustomerCollectionAllocations
            .Where(a => a.TenantId == tenantId && a.ReversedAt == null)
            .Select(a => new { a.CustomerLedgerId, a.AppliedAmount })
            .ToListAsync(cancellationToken);
        var allocByLedger = allocs.GroupBy(a => a.CustomerLedgerId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.AppliedAmount));

        var approvals = await _db.CreditLimitApprovals
            .Where(a => ids.Contains(a.CustomerId) && a.State == CreditLimitApprovalState.Approved)
            .Select(a => new { a.CustomerId, a.ApprovedAmount, a.ApprovedAt })
            .ToListAsync(cancellationToken);
        var limits = approvals
            .GroupBy(a => a.CustomerId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.ApprovedAt).First().ApprovedAmount);

        var rows = new List<CustomerBalanceRow>();
        foreach (var c in customers)
        {
            var mine = ledger.Where(l => l.CustomerId == c.Id).ToList();
            var posted = mine.Where(l => l.State == CustomerLedgerState.Posted).OrderBy(l => l.PostedAt).ToList();
            var balance = posted.Sum(l => l.Delta);
            var pending = mine.Where(l => l.State == CustomerLedgerState.AuthorizedPending).Sum(l => l.Delta);
            if (balance == 0m && pending == 0m) continue;

            var row = new CustomerBalanceRow
            {
                CustomerId = c.Id, Name = c.Name, MobileNumber = c.MobileNumber,
                PostedBalance = balance, PendingAuthorized = pending,
            };
            limits.TryGetValue(c.Id, out var limit);
            row.ApprovedLimit = limit;
            row.OverLimit = limit.HasValue && (balance + pending) > limit.Value;

            // Ageing uses RECORDED allocations: open = charge - unreversed allocations.
            // A reversal stamps ReversedAt on its allocations, so the original debt
            // reopens at its real age. Reversal rows themselves are not charges.
            var aged = 0m;
            // C4 final run, G-01 (maintainer decision): an opening due has no known
            // invoice history, so it is never placed in an age bucket - it stays in
            // UnagedBalance instead of inventing historical invoice dates.
            foreach (var charge in posted.Where(l => l.Delta > 0m && l.RefType != "CollectionReversal"
                                                  && l.RefType != "OpeningBalance"))
            {
                allocByLedger.TryGetValue(charge.Id, out var paid);
                var open = charge.Delta - paid;
                if (open <= 0m) continue;
                aged += open;
                var days = (int)(now - charge.PostedAt).TotalDays;
                if (days <= 30) row.Age0To30 += open;
                else if (days <= 60) row.Age31To60 += open;
                else if (days <= 90) row.Age61To90 += open;
                else row.Age90Plus += open;
            }
            row.UnagedBalance = balance - aged;
            rows.Add(row);
        }

        rows = rows.OrderByDescending(r => r.PostedBalance).ThenBy(r => r.Name).ToList();
        return Result<CustomerBalancesReportResponse>.Success(new CustomerBalancesReportResponse
        {
            AsOfUtc = now, Rows = rows,
            TotalPostedBalance = rows.Sum(r => r.PostedBalance),
            TotalPendingAuthorized = rows.Sum(r => r.PendingAuthorized),
        });
    }

    private class LedgerRow
    {
        public Guid Id { get; set; }
        public string RefType { get; set; } = string.Empty;
        public Guid CustomerId { get; set; }
        public CustomerLedgerState State { get; set; }
        public decimal Delta { get; set; }
        public DateTime PostedAt { get; set; }
    }
}