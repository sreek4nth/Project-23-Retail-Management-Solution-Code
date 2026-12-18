namespace BoutiquePOS.Application.Features.Units;

// W1 slice 6b (NR-05): exact unit conversion. Nothing is rounded: a quantity that does not convert
// exactly is refused, so stock (kept in the base unit) never changes by rounding.
public static class UnitConversion
{
    public const int MaxFactorDecimals = 6;

    private static bool Fits(decimal value, int decimals) => decimal.Round(value, decimals) == value;

    /// <summary>Checks a factor for an extra unit: 1 of the unit must be an allowed base quantity.</summary>
    public static string? CheckFactor(decimal factor, string baseCode, int baseDecimals)
    {
        if (factor <= 0) return "The factor must be more than 0.";
        if (!Fits(factor, MaxFactorDecimals)) return $"The factor can have at most {MaxFactorDecimals} decimal places.";
        if (!Fits(factor, baseDecimals))
            return $"1 of this unit would be {factor} {baseCode}, but {baseCode} allows {baseDecimals} decimal places.";
        return null;
    }

    /// <summary>Converts a quantity in a unit to the base unit, or gives the reason it cannot.</summary>
    public static (decimal? BaseQuantity, string? Error) ToBase(
        decimal quantity, string unitCode, int unitDecimals, decimal factor, string baseCode, int baseDecimals)
    {
        if (factor <= 0) return (null, "The factor must be more than 0.");
        if (!Fits(quantity, unitDecimals))
            return (null, $"{unitCode} allows {unitDecimals} decimal places.");
        var baseQuantity = quantity * factor;
        if (!Fits(baseQuantity, baseDecimals))
            return (null, $"{quantity} {unitCode} is {baseQuantity} {baseCode}, but {baseCode} allows {baseDecimals} decimal places.");
        return (baseQuantity, null);
    }
}
