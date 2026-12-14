namespace BoutiquePOS.Application.Common.Billing;

/// <summary>
/// C4 P0-1 correction: derives the refundable amount for a returned quantity from
/// the ORIGINAL POSTED sale line (TaxableAmount + GstAmount, which already carry the
/// line discount and the proportionally allocated invoice discount - see
/// SaleCalculator.CalculateSale). Never derives from UnitPrice, current price,
/// current tax configuration, or current stock cost.
///
/// Deterministic cumulative-target rounding:
///   target(n) = Round2(posted * cumulativeReturnedQty / soldQty)
///   this return = target(after) - alreadyAllocated(before)
/// so any sequence of partial returns on a line always sums to the same rounded
/// cumulative amount (path-independent), and the return that brings the line to its
/// full sold quantity receives exactly the remaining posted residual. The sum of all
/// returns for a fully returned line therefore equals the posted line exactly.
///
/// Rounding: 2dp, MidpointRounding.AwayFromZero - same rule as SaleCalculator.
/// Taxable and GST are allocated independently; refund = taxable + GST.
/// </summary>
public static class ReturnAllocator
{
    private const MidpointRounding Rounding = MidpointRounding.AwayFromZero;

    public record PostedLine(decimal SoldQuantity, decimal TaxableAmount, decimal GstAmount);

    public record PriorReturns(decimal Quantity, decimal TaxableAmount, decimal GstAmount)
    {
        public static readonly PriorReturns None = new(0m, 0m, 0m);
    }

    public record Allocation(decimal TaxableAmount, decimal GstAmount)
    {
        public decimal RefundAmount => TaxableAmount + GstAmount;
    }

    /// <summary>
    /// Allocates the posted line value for <paramref name="returnQuantity"/> units,
    /// given what has already been allocated to earlier returns on the same line.
    /// Throws for impossible inputs; callers validate quantity eligibility first and
    /// translate business failures into Result.Failure.
    /// </summary>
    public static Allocation Allocate(PostedLine line, PriorReturns prior, decimal returnQuantity)
    {
        if (line.SoldQuantity <= 0m)
            throw new ArgumentOutOfRangeException(nameof(line), "Sold quantity must be positive.");
        if (returnQuantity <= 0m)
            throw new ArgumentOutOfRangeException(nameof(returnQuantity), "Return quantity must be positive.");
        if (prior.Quantity < 0m)
            throw new ArgumentOutOfRangeException(nameof(prior), "Prior returned quantity cannot be negative.");

        var cumulative = prior.Quantity + returnQuantity;
        if (cumulative > line.SoldQuantity)
            throw new InvalidOperationException(
                $"Cumulative return quantity {cumulative} exceeds sold quantity {line.SoldQuantity}.");

        decimal taxable, gst;
        if (cumulative == line.SoldQuantity)
        {
            // Final units on the line: take exactly the remaining posted residual.
            taxable = line.TaxableAmount - prior.TaxableAmount;
            gst     = line.GstAmount     - prior.GstAmount;
        }
        else
        {
            taxable = Round(line.TaxableAmount * cumulative / line.SoldQuantity) - prior.TaxableAmount;
            gst     = Round(line.GstAmount     * cumulative / line.SoldQuantity) - prior.GstAmount;
        }

        // Defensive clamp for legacy prior rows allocated under the pre-correction
        // rule: never negative, never more than what remains on the posted line.
        taxable = Clamp(taxable, line.TaxableAmount - prior.TaxableAmount);
        gst     = Clamp(gst,     line.GstAmount     - prior.GstAmount);

        return new Allocation(taxable, gst);
    }

    private static decimal Clamp(decimal value, decimal remaining) =>
        Math.Max(0m, Math.Min(value, Math.Max(0m, remaining)));

    public static decimal Round(decimal value) => Math.Round(value, 2, Rounding);
}
