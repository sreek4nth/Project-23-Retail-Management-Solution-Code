using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Finance;

/// <summary>
/// W4 slice 3 (NR-17; W4-02; inherited gap G-19): what is still open on each posted bill of one supplier in one
/// legal entity's books. For each bill: the bill amount, less its later cash discounts (net of reversals), less
/// purchase returns made against that bill, less the payments put against it (not reversed). Credits that point
/// at no bill (payments from before W4, returns without a bill) are then applied oldest bill first, the same
/// convention as the payables ageing. The total open equals the supplier's payable in these books (when credits
/// do not exceed bills).
/// </summary>
public static class SupplierBillsOpen
{
    public sealed record OpenBill(Guid SupplierBillId, string BillNumber, DateTime PostedAt, decimal Amount, decimal Open);

    public static async Task<List<OpenBill>> ComputeAsync(IAppDbContext db, Guid tenantId, Guid supplierId, Guid? legalEntityId, CancellationToken ct)
    {
        var rows = await db.SupplierLedgers.AsNoTracking().IgnoreQueryFilters()
            .Where(l => l.TenantId == tenantId && l.SupplierId == supplierId && l.LegalEntityId == legalEntityId)
            .Select(l => new { l.MovementType, l.ReferenceId, l.AmountDelta, l.OccurredAt })
            .ToListAsync(ct);

        var bills = rows.Where(r => r.MovementType == SupplierLedgerMovementType.BillPosted)
            .GroupBy(r => r.ReferenceId)
            .Select(g => new { BillId = g.Key, Amount = g.Sum(x => x.AmountDelta), At = g.Min(x => x.OccurredAt) })
            .OrderBy(b => b.At).ThenBy(b => b.BillId).ToList();
        if (bills.Count == 0) return new List<OpenBill>();
        var billIds = bills.Select(b => b.BillId).ToList();

        var numbers = await db.SupplierBills.AsNoTracking().IgnoreQueryFilters()
            .Where(b => b.TenantId == tenantId && billIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.BillNumber, ct);

        // Credits that name a bill.
        var linked = billIds.ToDictionary(id => id, _ => 0m);
        var discountIds = rows.Where(r => r.MovementType is SupplierLedgerMovementType.CashDiscount or SupplierLedgerMovementType.CashDiscountReversal)
            .Select(r => r.ReferenceId).Distinct().ToList();
        var discountBill = await db.SupplierCashDiscounts.AsNoTracking().IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId && discountIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.SupplierBillId, ct);
        var returnIds = rows.Where(r => r.MovementType == SupplierLedgerMovementType.PurchaseReturnCredit).Select(r => r.ReferenceId).Distinct().ToList();
        var returnBill = await db.PurchaseReturns.AsNoTracking().IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId && returnIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.SupplierBillId, ct);
        var paymentIds = rows.Where(r => r.MovementType == SupplierLedgerMovementType.PaymentPosted).Select(r => r.ReferenceId).Distinct().ToList();
        var allocations = await db.SupplierPaymentAllocations.AsNoTracking().IgnoreQueryFilters()
            .Where(a => a.TenantId == tenantId && paymentIds.Contains(a.SupplierPaymentId))
            .Select(a => new { a.SupplierPaymentId, a.SupplierBillId, a.Amount, a.ReversedAt })
            .ToListAsync(ct);
        var paymentsWithAllocations = allocations.Select(a => a.SupplierPaymentId).ToHashSet();
        var reversedPayments = rows.Where(r => r.MovementType == SupplierLedgerMovementType.PaymentReversed).Select(r => r.ReferenceId).ToHashSet();

        var unlinked = 0m;   // positive = credit not tied to a bill
        foreach (var r in rows)
        {
            switch (r.MovementType)
            {
                case SupplierLedgerMovementType.CashDiscount:
                case SupplierLedgerMovementType.CashDiscountReversal:
                    if (discountBill.TryGetValue(r.ReferenceId, out var db1) && linked.ContainsKey(db1)) linked[db1] += r.AmountDelta;
                    else unlinked -= r.AmountDelta;
                    break;
                case SupplierLedgerMovementType.PurchaseReturnCredit:
                    if (returnBill.TryGetValue(r.ReferenceId, out var rb) && rb is Guid rbid && linked.ContainsKey(rbid)) linked[rbid] += r.AmountDelta;
                    else unlinked -= r.AmountDelta;
                    break;
                case SupplierLedgerMovementType.PaymentPosted:
                    // A W4 payment is counted through its allocations (plus anything it left unallocated);
                    // an older payment with no allocations is an unlinked credit. A reversed payment counts nothing.
                    if (reversedPayments.Contains(r.ReferenceId)) break;
                    if (paymentsWithAllocations.Contains(r.ReferenceId))
                    {
                        var put = allocations.Where(a => a.SupplierPaymentId == r.ReferenceId && a.ReversedAt == null).Sum(a => a.Amount);
                        unlinked += -r.AmountDelta - put;
                    }
                    else unlinked -= r.AmountDelta;
                    break;
                case SupplierLedgerMovementType.PaymentReversed:
                case SupplierLedgerMovementType.BillPosted:
                    break;
                default:
                    unlinked -= r.AmountDelta;   // adjustments and write-offs: a negative row is a credit
                    break;
            }
        }
        foreach (var a in allocations.Where(a => a.ReversedAt == null && !reversedPayments.Contains(a.SupplierPaymentId)))
            if (linked.ContainsKey(a.SupplierBillId)) linked[a.SupplierBillId] -= a.Amount;

        var list = new List<OpenBill>();
        foreach (var b in bills)
        {
            var open = b.Amount + linked[b.BillId];
            if (unlinked > 0m && open > 0m)
            {
                var take = Math.Min(unlinked, open);
                open -= take;
                unlinked -= take;
            }
            list.Add(new OpenBill(b.BillId, numbers.TryGetValue(b.BillId, out var n) ? n : "(bill)", b.At, b.Amount, Math.Round(open, 2)));
        }
        return list;
    }
}
