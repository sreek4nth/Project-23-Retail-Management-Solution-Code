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
            .Select(l => new LedgerRow { Id = l.Id, RefType = l.ReferenceType, CustomerId = l.CustomerId, State = l.State, Delta = l.AmountDelta, PostedAt = l.PostedAt, EntityId = l.LegalEntityId, RefId = l.ReferenceId })
            .ToListAsync(cancellationToken);

        // W4 slice 1: per-entity totals over all rows (each row once); then keep the chosen entity only.
        var entityNames = await _db.LegalEntities.AsNoTracking().Where(e => e.TenantId == tenantId)
            .ToDictionaryAsync(e => e.Id, e => e.Name, cancellationToken);
        var entityTotals = ledger.Where(l => l.State == CustomerLedgerState.Posted)
            .GroupBy(l => l.EntityId)
            .Select(g => new EntityTotal { LegalEntityId = g.Key, Name = g.Key is Guid id && entityNames.TryGetValue(id, out var n) ? n : "(no entity)", Total = g.Sum(x => x.Delta) })
            .Where(t => t.Total != 0m).OrderBy(t => t.Name).ToList();
        var customerTotals = ledger.Where(l => l.State == CustomerLedgerState.Posted).GroupBy(l => l.CustomerId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Delta));
        var pendingTotals = ledger.Where(l => l.State == CustomerLedgerState.AuthorizedPending).GroupBy(l => l.CustomerId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Delta));
        if (request.LegalEntityId is Guid only)
            ledger = ledger.Where(l => l.EntityId == only).ToList();

        var allocs = await _db.CustomerCollectionAllocations
            .Where(a => a.TenantId == tenantId && a.ReversedAt == null)
            .Select(a => new { a.CustomerLedgerId, a.AppliedAmount })
            .ToListAsync(cancellationToken);
        var allocByLedger = allocs.GroupBy(a => a.CustomerLedgerId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.AppliedAmount));
        // W5.1-0c (F-47): dues lowered by returns of goods from a bill are no longer open (so they are not aged).
        await BoutiquePOS.Application.Features.Returns.Common.CreditReturnRule.AddLoweredToAppliedAsync(
            _db, tenantId,
            ledger.Where(l => l.State == CustomerLedgerState.Posted && l.Delta > 0m).Select(l => (l.Id, l.RefType, l.RefId, l.Delta)),
            allocByLedger, cancellationToken);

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
            // The credit limit is per customer (all entities) until DEC-07h/DEC-01 say otherwise.
            customerTotals.TryGetValue(c.Id, out var allPosted);
            pendingTotals.TryGetValue(c.Id, out var allPending);
            row.OverLimit = limit.HasValue && (allPosted + allPending) > limit.Value;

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
            LegalEntityId = request.LegalEntityId,
            Entities = entityTotals,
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
        public Guid? EntityId { get; set; }
        public Guid? RefId { get; set; }
    }
}