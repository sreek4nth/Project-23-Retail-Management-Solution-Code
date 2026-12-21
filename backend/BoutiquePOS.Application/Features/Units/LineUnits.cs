using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Units;

// W1 slice 6c (NR-05): a quantity typed in one of the item's units on a Stock Entry or PO line.
// The server converts it exactly to the base unit (stock is kept in the base unit) and keeps the
// unit code, factor and typed quantity as they were, so a later factor change does not change old lines.
// Cost price stays per base unit (decision for W1: no cost rounding; a cost-per-unit rule is DEC-04).

public sealed record LineUnitSnapshot(string Code, decimal Factor, decimal EnteredQuantity);

public sealed record LineUnitResult(int BaseQuantity, LineUnitSnapshot? Snapshot, string? Error);

public static class LineUnits
{
    /// <summary>
    /// No unit chosen: the base quantity is used as before. Unit chosen: the typed quantity is converted
    /// exactly; these screens keep whole base quantities (as before), so a result with decimals is refused.
    /// </summary>
    public static async Task<LineUnitResult> ResolveAsync(IAppDbContext db, Guid tenantId, Guid variantId,
        Guid? unitId, decimal? enteredQuantity, int baseQuantity, CancellationToken ct)
    {
        if (unitId is null)
            return new LineUnitResult(baseQuantity, null, null);

        if (enteredQuantity is not > 0m)
            return new LineUnitResult(0, null, "Quantity must be greater than zero.");

        var units = await db.ProductVariantUnits.AsNoTracking()
            .Where(x => x.ProductVariantId == variantId && x.TenantId == tenantId)
            .Select(x => new { x.UnitOfMeasureId, x.IsBase, x.Factor, x.UnitOfMeasure.Code, x.UnitOfMeasure.DecimalPlaces, x.UnitOfMeasure.IsActive })
            .ToListAsync(ct);
        var chosen = units.FirstOrDefault(u => u.UnitOfMeasureId == unitId);
        var baseUnit = units.FirstOrDefault(u => u.IsBase);
        if (chosen is null || baseUnit is null)
            return new LineUnitResult(0, null, "This unit is not set for the item.");
        if (!chosen.IsActive)
            return new LineUnitResult(0, null, $"Unit {chosen.Code} is inactive.");

        var (converted, error) = UnitConversion.ToBase(
            enteredQuantity.Value, chosen.Code, chosen.DecimalPlaces, chosen.Factor, baseUnit.Code, baseUnit.DecimalPlaces);
        if (error is not null)
            return new LineUnitResult(0, null, error);
        if (converted!.Value != decimal.Truncate(converted.Value))
            return new LineUnitResult(0, null,
                $"{enteredQuantity} {chosen.Code} is {converted} {baseUnit.Code}. This screen takes whole {baseUnit.Code} only.");
        if (converted.Value > int.MaxValue)
            return new LineUnitResult(0, null, "Quantity is too large.");

        return new LineUnitResult((int)converted.Value, new LineUnitSnapshot(chosen.Code, chosen.Factor, enteredQuantity.Value), null);
    }

    /// <summary>
    /// W2 slice 4b (GAP-W1-026): a later line (a return of a sale line, a receipt of a PO line) in the
    /// unit of the original line. Uses the factor saved on the original line, never today's factor.
    /// When the base quantity is a whole number of that unit, returns "2 TIN"; otherwise (for example
    /// 5 LTR from a 20 LTR tin) the line stays in the base unit only (null).
    /// </summary>
    public static LineUnitSnapshot? FromOriginal(string? code, decimal? factor, decimal baseQuantity)
    {
        if (string.IsNullOrEmpty(code) || factor is not > 0m)
            return null;
        var units = baseQuantity / factor.Value;
        return units == decimal.Truncate(units) && units > 0m
            ? new LineUnitSnapshot(code, factor.Value, units)
            : null;
    }

    /// <summary>
    /// W2 slice 4a (GAP-W1-026): a sale line typed in one of the item's units. Same exact conversion
    /// and checks as above, but billing keeps decimal base quantities (Sale lines are decimal), so a
    /// result such as 0.5 TIN = 10 LTR is allowed when the base unit allows it. The factor is taken
    /// from the item's unit setup now and saved on the line, so a later factor change does not
    /// change posted lines.
    /// </summary>
    public static async Task<(decimal BaseQuantity, LineUnitSnapshot? Snapshot, string? Error)> ResolveForSaleAsync(
        IAppDbContext db, Guid tenantId, Guid variantId, Guid unitId, decimal? enteredQuantity, CancellationToken ct)
    {
        if (enteredQuantity is not > 0m)
            return (0m, null, "Quantity must be greater than zero.");

        var units = await db.ProductVariantUnits.AsNoTracking()
            .Where(x => x.ProductVariantId == variantId && x.TenantId == tenantId)
            .Select(x => new { x.UnitOfMeasureId, x.IsBase, x.Factor, x.UnitOfMeasure.Code, x.UnitOfMeasure.DecimalPlaces, x.UnitOfMeasure.IsActive })
            .ToListAsync(ct);
        var chosen = units.FirstOrDefault(u => u.UnitOfMeasureId == unitId);
        var baseUnit = units.FirstOrDefault(u => u.IsBase);
        if (chosen is null || baseUnit is null)
            return (0m, null, "This unit is not set for the item.");
        if (!chosen.IsActive)
            return (0m, null, $"Unit {chosen.Code} is inactive.");

        var (converted, error) = UnitConversion.ToBase(
            enteredQuantity.Value, chosen.Code, chosen.DecimalPlaces, chosen.Factor, baseUnit.Code, baseUnit.DecimalPlaces);
        if (error is not null)
            return (0m, null, error);

        return (converted!.Value, new LineUnitSnapshot(chosen.Code, chosen.Factor, enteredQuantity.Value), null);
    }
}
