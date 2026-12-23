using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.Common;

/// <summary>
/// W5.1-0c (F-47, W5 review section 7, sir's option A). Goods returned from a bill that the customer has
/// not fully paid first lower what the customer still owes on that bill; only money really received can be
/// paid back (cash, UPI, store credit or exchange credit).
///
///   still owed on the bill = its credit due - money put against that due (unreversed allocations)
///                            - dues already lowered by earlier returns of this bill
///   lowered by this return = min(return value, still owed on the bill)
///   money to pay back      = return value - lowered by this return
///
/// The lowering is a new customer-ledger row (ReferenceType "SaleReturn", ReferenceId = the return, negative
/// amount) in the same books (shop and legal entity) as the bill's due. Nothing earlier is changed: the bill,
/// its due, collections and earlier returns stay as they are. Because every return lowers the dues first,
/// the money paid back over all returns of a bill can never be more than the money received for it.
/// </summary>
public static class CreditReturnRule
{
    public const string LedgerReferenceType = "SaleReturn";

    public sealed record Outstanding(decimal Amount, Guid? CustomerId, Guid? ShopId, Guid? LegalEntityId);

    /// <summary>
    /// What the customer still owes on this bill. With <paramref name="lockRows"/> the bill's due rows are
    /// locked (FOR UPDATE), so a collection or another return on the same bill waits for this one.
    /// </summary>
    public static async Task<Outstanding> OutstandingAsync(
        IAppDbContext db, Guid tenantId, Guid saleId, bool lockRows, CancellationToken ct)
    {
        List<CustomerLedger> debits = lockRows && db.Database.IsRelational()
            ? await db.CustomerLedgers
                .FromSqlRaw(
                    "SELECT * FROM customer_ledgers WHERE \"TenantId\" = {0} AND \"ReferenceType\" = 'Sale' AND \"ReferenceId\" = {1} AND \"State\" = 0 AND \"AmountDelta\" > 0 ORDER BY \"PostedAt\", \"Id\" FOR UPDATE",
                    tenantId, saleId)
                .IgnoreQueryFilters()
                .ToListAsync(ct)
            : await db.CustomerLedgers.AsNoTracking().IgnoreQueryFilters()
                .Where(l => l.TenantId == tenantId && l.ReferenceType == "Sale" && l.ReferenceId == saleId
                            && l.State == CustomerLedgerState.Posted && l.AmountDelta > 0m)
                .OrderBy(l => l.PostedAt).ThenBy(l => l.Id)
                .ToListAsync(ct);
        if (debits.Count == 0)
            return new Outstanding(0m, null, null, null);

        var ids = debits.Select(d => d.Id).ToList();
        var allocated = await db.CustomerCollectionAllocations.AsNoTracking().IgnoreQueryFilters()
            .Where(a => a.TenantId == tenantId && a.ReversedAt == null && ids.Contains(a.CustomerLedgerId))
            .SumAsync(a => (decimal?)a.AppliedAmount, ct) ?? 0m;
        var lowered = (await LoweredBySaleAsync(db, tenantId, new[] { saleId }, ct)).GetValueOrDefault(saleId);

        var open = debits.Sum(d => d.AmountDelta) - allocated - lowered;
        var first = debits[0];
        return new Outstanding(Math.Max(0m, open), first.CustomerId, first.ShopId, first.LegalEntityId);
    }

    /// <summary>Dues already lowered by returns, per bill (a positive amount).</summary>
    public static async Task<Dictionary<Guid, decimal>> LoweredBySaleAsync(
        IAppDbContext db, Guid tenantId, IEnumerable<Guid> saleIds, CancellationToken ct)
    {
        var ids = saleIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, decimal>();
        var rows = await (
            from l in db.CustomerLedgers.AsNoTracking().IgnoreQueryFilters()
            join r in db.SaleReturns.AsNoTracking().IgnoreQueryFilters() on l.ReferenceId equals (Guid?)r.Id
            where l.TenantId == tenantId && r.TenantId == tenantId && l.ReferenceType == LedgerReferenceType
                  && l.State == CustomerLedgerState.Posted && ids.Contains(r.OriginalSaleId)
            select new { r.OriginalSaleId, l.AmountDelta }
        ).ToListAsync(ct);
        return rows.GroupBy(x => x.OriginalSaleId).ToDictionary(g => g.Key, g => -g.Sum(x => x.AmountDelta));
    }

    /// <summary>
    /// Adds the dues lowered by returns to the money already put against each bill's due rows (oldest row
    /// first), so "open" on a due = due - collections - returns. Used by collections, open dues and ageing.
    /// </summary>
    public static async Task AddLoweredToAppliedAsync(
        IAppDbContext db, Guid tenantId, IEnumerable<(Guid LedgerId, string ReferenceType, Guid? ReferenceId, decimal Amount)> dues,
        Dictionary<Guid, decimal> appliedByLedger, CancellationToken ct)
    {
        var saleDues = dues.Where(d => d.ReferenceType == "Sale" && d.ReferenceId is not null).ToList();
        if (saleDues.Count == 0) return;
        var lowered = await LoweredBySaleAsync(db, tenantId, saleDues.Select(d => d.ReferenceId!.Value), ct);
        foreach (var bySale in saleDues.GroupBy(d => d.ReferenceId!.Value))
        {
            if (!lowered.TryGetValue(bySale.Key, out var left) || left <= 0m) continue;
            foreach (var due in bySale)
            {
                if (left <= 0m) break;
                appliedByLedger.TryGetValue(due.LedgerId, out var paid);
                var room = Math.Max(0m, due.Amount - paid);
                var take = Math.Min(room, left);
                appliedByLedger[due.LedgerId] = paid + take;
                left -= take;
            }
        }
    }
}
