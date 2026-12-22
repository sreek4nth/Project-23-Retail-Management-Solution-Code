using System.Text.Json;

namespace BoutiquePOS.Application.Common.Shifts;

/// <summary>One line of a drawer count: a note or coin value and how many of them.</summary>
public class DenominationCount
{
    public int Value { get; set; }
    public int Count { get; set; }
}

/// <summary>
/// W4 slice 5 (CTL-04, CTL-06; check W4-05): counting the drawer note by note. Only Indian rupee notes and coins
/// that are legal tender are accepted; the total of the count must be the counted cash exactly. The count is kept
/// with the shift close (it is not used to change the expected cash or to hide a variance).
/// </summary>
public static class CashCount
{
    public static readonly int[] Values = { 2000, 500, 200, 100, 50, 20, 10, 5, 2, 1 };

    /// <summary>The cleaned count (value order, zero lines dropped) or an error text.</summary>
    public static (List<DenominationCount>? Lines, string? Error) Check(IEnumerable<DenominationCount>? input, decimal countedCash)
    {
        var lines = (input ?? Enumerable.Empty<DenominationCount>()).ToList();
        if (lines.Select(l => l.Value).Distinct().Count() != lines.Count)
            return (null, "Each note or coin may be listed once.");
        foreach (var l in lines)
        {
            if (!Values.Contains(l.Value)) return (null, $"₹{l.Value} is not a note or coin that can be counted.");
            if (l.Count < 0 || l.Count > 100000) return (null, $"The number of ₹{l.Value} must be between 0 and 100000.");
        }
        var total = lines.Sum(l => (decimal)l.Value * l.Count);
        if (total != countedCash)
            return (null, $"The notes and coins add up to {total:0.00}, not the {countedCash:0.00} entered as counted.");
        return (lines.Where(l => l.Count > 0).OrderByDescending(l => l.Value).ToList(), null);
    }

    public static string ToJson(List<DenominationCount> lines) => JsonSerializer.Serialize(lines);

    public static List<DenominationCount>? FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<List<DenominationCount>>(json);
}
