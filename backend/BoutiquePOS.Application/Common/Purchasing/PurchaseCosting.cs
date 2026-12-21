using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Purchasing;

// W3 slice 3 (NR-12, NR-14, NR-17; check W3-01). Purchase costing rules come from company settings
// (DEC-04 is open, so every rule defaults to "not_set" and values used in tests are synthetic).
//   - A rule that a document needs but is not set blocks only that part: free goods are refused at
//     receipt; a bill still posts its payable (the printed amount is a fact) but is "Not allocated".
//   - Allocation is done once, when the bill posts, and frozen on the bill and its lines together
//     with the rules used. It never changes stock value (DEC-04h: whether a bill corrects stock cost
//     after the receipt is open) and is never redone for old bills (no historical repricing).
//   - Payable check: sum of landed values + GST left out of cost + remainder kept separate = bill total.
public sealed record PurchaseCostingPolicy(string FreeGoods, string Charges, string Gst, string Remainder)
{
    public const string NotSet = "not_set";
    public const string FreeGoodsKey = "purchase.free_goods_cost";
    public const string ChargesKey = "purchase.charges_allocation";
    public const string GstKey = "purchase.gst_in_cost";
    public const string RemainderKey = "purchase.allocation_remainder";

    public string Snapshot => $"free_goods_cost={FreeGoods}; charges_allocation={Charges}; gst_in_cost={Gst}; allocation_remainder={Remainder}";

    public static async Task<PurchaseCostingPolicy> ReadAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var keys = new[] { FreeGoodsKey, ChargesKey, GstKey, RemainderKey };
        var stored = await db.ConfigurationValues.AsNoTracking()
            .Where(v => v.TenantId == tenantId && keys.Contains(v.Key) && v.Level == ConfigLevel.Group
                        && v.ScopeId == Guid.Empty && v.IsCurrent)
            .Select(v => new { v.Key, v.Value })
            .ToListAsync(ct);
        string Value(string key) =>
            stored.FirstOrDefault(s => s.Key == key)?.Value is { Length: > 0 } v ? v
            : SettingRegistry.Default.Find(key)?.DefaultValue ?? NotSet;
        return new PurchaseCostingPolicy(Value(FreeGoodsKey), Value(ChargesKey), Value(GstKey), Value(RemainderKey));
    }
}

public static class PurchaseCosting
{
    public const string RuleMissingCode = "costing_rule_missing";

    public static decimal LineNet(SupplierBillLineItem l) => l.LineSubTotal - l.LineDiscountAmount;

    /// <summary>Bill total from its parts: lines (value - line discount + tax) - bill discount + freight + other + rounding.</summary>
    public static decimal GrandTotal(SupplierBill bill, IEnumerable<SupplierBillLineItem> lines) =>
        lines.Sum(l => LineNet(l) + l.LineTaxAmount) - bill.BillDiscountAmount + bill.FreightAmount + bill.OtherChargesAmount + bill.RoundingAmount;

    /// <summary>Allocates the bill's cost parts to its lines under the policy and freezes the result.</summary>
    public static void Allocate(SupplierBill bill, IReadOnlyList<SupplierBillLineItem> lines, PurchaseCostingPolicy policy)
    {
        bill.CostingPolicy = policy.Snapshot;
        var hasCharges = bill.BillDiscountAmount != 0m || bill.FreightAmount != 0m || bill.OtherChargesAmount != 0m;
        var hasTax = lines.Any(l => l.LineTaxAmount != 0m);
        var hasFree = lines.Any(l => l.FreeQuantity != 0m);

        var missing = new List<string>();
        if (hasFree && policy.FreeGoods == PurchaseCostingPolicy.NotSet) missing.Add($"{PurchaseCostingPolicy.FreeGoodsKey} (DEC-04a)");
        if (hasCharges && policy.Charges == PurchaseCostingPolicy.NotSet) missing.Add($"{PurchaseCostingPolicy.ChargesKey} (DEC-04b/c)");
        if (hasTax && policy.Gst == PurchaseCostingPolicy.NotSet) missing.Add($"{PurchaseCostingPolicy.GstKey} (DEC-04d)");
        if (missing.Count > 0)
        {
            bill.CostingStatus = Cut("Not allocated: costing rule not set - " + string.Join(", ", missing));
            bill.AllocationRemainder = null;
            foreach (var l in lines)
            {
                l.AllocatedBillDiscount = null;
                l.AllocatedCharges = null;
                l.IncludedTax = null;
                l.AllocatedRemainder = null;
                l.LandedValue = null;
                l.LandedUnitCost = null;
            }
            return;
        }

        // Weights for sharing the bill discount and the charges.
        var weights = lines.Select(l => policy.Charges == "by_quantity" ? l.BilledQuantity + l.FreeQuantity : LineNet(l)).ToList();
        var totalWeight = weights.Sum();
        var charges = bill.FreightAmount + bill.OtherChargesAmount;
        decimal Share(decimal amount, int i) =>
            amount == 0m || totalWeight == 0m ? 0m : Math.Round(amount * weights[i] / totalWeight, 2, MidpointRounding.AwayFromZero);

        decimal sharedDiscount = 0m, sharedCharges = 0m;
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            l.AllocatedBillDiscount = Share(bill.BillDiscountAmount, i);
            l.AllocatedCharges = Share(charges, i);
            l.IncludedTax = policy.Gst == "not_recoverable" ? l.LineTaxAmount : 0m;
            l.AllocatedRemainder = 0m;
            sharedDiscount += l.AllocatedBillDiscount.Value;
            sharedCharges += l.AllocatedCharges.Value;
        }

        // Paise left over from sharing, plus the bill's rounding.
        var remainder = (charges - sharedCharges) - (bill.BillDiscountAmount - sharedDiscount) + bill.RoundingAmount;
        var note = string.Empty;
        if (remainder != 0m && policy.Remainder == "largest_line" && lines.Count > 0)
        {
            var largest = Enumerable.Range(0, lines.Count).OrderByDescending(i => weights[i]).ThenBy(i => lines[i].LineNumber).First();
            lines[largest].AllocatedRemainder = remainder;
            bill.AllocationRemainder = 0m;
        }
        else
        {
            bill.AllocationRemainder = remainder;
            if (remainder != 0m && policy.Remainder == PurchaseCostingPolicy.NotSet)
                note = $"; remainder {remainder:0.00} kept separate - {PurchaseCostingPolicy.RemainderKey} not set (DEC-04e)";
        }

        foreach (var l in lines)
        {
            l.LandedValue = LineNet(l) - l.AllocatedBillDiscount!.Value + l.AllocatedCharges!.Value + l.IncludedTax!.Value + l.AllocatedRemainder!.Value;
            // Zero-cost free units carry no value, so the paid units carry it all; spread shares it over both.
            var units = policy.FreeGoods == "zero_cost" ? l.BilledQuantity : l.BilledQuantity + l.FreeQuantity;
            l.LandedUnitCost = units > 0m ? Math.Round(l.LandedValue.Value / units, 4, MidpointRounding.AwayFromZero) : null;
        }
        bill.CostingStatus = Cut("Allocated; stock value not adjusted (DEC-04h)" + note);
    }

    private static string Cut(string text) => text.Length <= 300 ? text : text[..300];
}
