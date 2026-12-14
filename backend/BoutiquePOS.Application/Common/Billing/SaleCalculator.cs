using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Common.Billing;

public static class SaleCalculator
{
    private const MidpointRounding Rounding = MidpointRounding.AwayFromZero;

    public record SaleLineCalcInput(
        Guid ProductVariantId,
        decimal Quantity,
        decimal UnitPrice,
        decimal GstRate,
        bool TaxInclusive,
        DiscountType? LineDiscountType,
        decimal? LineDiscountValue);

    public record SaleLineCalcResult(
        Guid ProductVariantId,
        decimal Quantity,
        decimal LineSubtotal,
        decimal LineDiscountAmount,
        decimal TaxableAmount,
        decimal GstRate,
        decimal GstAmount,
        decimal LineTotal,
        bool TaxInclusive);

    public record SaleCalculationResult(
        List<SaleLineCalcResult> Lines,
        decimal SubTotal,
        decimal ItemDiscountTotal,
        decimal InvoiceDiscountAmount,
        decimal TaxableTotal,
        decimal GstTotal,
        decimal GrandTotal);

    public static decimal CalculateLineDiscountAmount(
        decimal lineSubtotal,
        DiscountType? discountType,
        decimal? discountValue)
    {
        if (discountType is null || discountValue is null || discountValue <= 0)
            return 0m;

        var amount = discountType == DiscountType.Percentage
            ? lineSubtotal * (Math.Clamp(discountValue.Value, 0, 100) / 100m)
            : discountValue.Value;

        return Math.Clamp(amount, 0, lineSubtotal);
    }

    public static SaleCalculationResult CalculateSale(
        List<SaleLineCalcInput> lines,
        DiscountType? invoiceDiscountType,
        decimal? invoiceDiscountValue)
    {
        var grossByLine = lines.ToDictionary(
            l => l.ProductVariantId,
            l => Round(l.Quantity * l.UnitPrice));

        var lineDiscountByLine = lines.ToDictionary(
            l => l.ProductVariantId,
            l => Round(CalculateLineDiscountAmount(
                grossByLine[l.ProductVariantId], l.LineDiscountType, l.LineDiscountValue)));

        var afterLineDiscountByLine = lines.ToDictionary(
            l => l.ProductVariantId,
            l => Round(grossByLine[l.ProductVariantId] - lineDiscountByLine[l.ProductVariantId]));

        var invoiceDiscountBasis = Round(afterLineDiscountByLine.Values.Sum());

        var invoiceDiscountAmount = Round(CalculateLineDiscountAmount(
            invoiceDiscountBasis, invoiceDiscountType, invoiceDiscountValue));

        var allocations = AllocateProportionally(
            afterLineDiscountByLine, invoiceDiscountAmount);

        var results = new List<SaleLineCalcResult>();
        foreach (var line in lines)
        {
            var afterLine = afterLineDiscountByLine[line.ProductVariantId];
            var allocatedDiscount = allocations[line.ProductVariantId];
            var amountAfterAllDiscounts = Round(afterLine - allocatedDiscount);
            var rate = line.GstRate;

            decimal net, tax;
            if (line.TaxInclusive && rate > 0m)
            {
                var divisor = 1m + (rate / 100m);
                net = Round(amountAfterAllDiscounts / divisor);
                tax = Round(amountAfterAllDiscounts - net);
            }
            else
            {
                net = amountAfterAllDiscounts;
                tax = Round(net * (rate / 100m));
            }

            results.Add(new SaleLineCalcResult(
                line.ProductVariantId,
                line.Quantity,
                grossByLine[line.ProductVariantId],
                lineDiscountByLine[line.ProductVariantId],
                net,
                rate,
                tax,
                Round(net + tax),
                line.TaxInclusive));
        }

        var subTotal = Round(results.Sum(r => r.TaxableAmount + r.GstAmount));
        var itemDiscountTotal = Round(lineDiscountByLine.Values.Sum());
        var taxableTotal = Round(results.Sum(r => r.TaxableAmount));
        var gstTotal = Round(results.Sum(r => r.GstAmount));
        var grandTotal = Round(taxableTotal + gstTotal);

        return new SaleCalculationResult(
            results,
            subTotal,
            itemDiscountTotal,
            invoiceDiscountAmount,
            taxableTotal,
            gstTotal,
            grandTotal);
    }

    private static Dictionary<Guid, decimal> AllocateProportionally(
        Dictionary<Guid, decimal> afterLineDiscountByLine,
        decimal total)
    {
        var result = new Dictionary<Guid, decimal>();
        if (total == 0m || afterLineDiscountByLine.Count == 0)
        {
            foreach (var id in afterLineDiscountByLine.Keys) result[id] = 0m;
            return result;
        }

        var basis = afterLineDiscountByLine.Values.Sum();
        if (basis == 0m)
        {
            foreach (var id in afterLineDiscountByLine.Keys) result[id] = 0m;
            return result;
        }

        decimal allocated = 0m;
        foreach (var (id, amount) in afterLineDiscountByLine)
        {
            var share = Round(total * (amount / basis));
            result[id] = share;
            allocated += share;
        }

        var residual = total - allocated;
        if (residual != 0m)
        {
            var largestLineId = afterLineDiscountByLine
                .OrderByDescending(kv => kv.Value)
                .First().Key;
            result[largestLineId] = Round(result[largestLineId] + residual);
        }

        return result;
    }

    private static decimal Round(decimal value) =>
        Math.Round(value, 2, Rounding);
}