using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Shifts;

namespace BoutiquePOS.Tests;

/// <summary>
/// GAP-W7-005: the business date a test must use for "today".
///
/// The product never uses the UTC calendar date for a business day. It resolves
/// the business day in shop time with <see cref="BusinessDayResolver"/>
/// (Asia/Kolkata, cutoff 04:00 by default). From 04:00 to 05:30 IST
/// (22:30 to 00:00 UTC) the UTC date is still yesterday while the business day
/// is already today, so tests that took DateOnly.FromDateTime(DateTime.UtcNow)
/// as "today" failed in that window only.
///
/// Fixtures and assertions that stand for a shift's or a report's business day
/// take it from here, through the same resolver and the same default shop
/// configuration that the product falls back to when a tenant has none.
/// Dates that the product validates against the UTC calendar date (supplier
/// payment, receipt, bill and return dates) stay on the UTC date on purpose.
/// </summary>
public static class TestBusinessDay
{
    /// <summary>The default shop configuration (Asia/Kolkata, cutoff 04:00).</summary>
    public static ShopConfiguration DefaultConfig() => new();

    /// <summary>The business day of a UTC instant under the given (or default) shop configuration.</summary>
    public static DateOnly Of(DateTime utcInstant, ShopConfiguration? config = null)
        => BusinessDayResolver.GetBusinessDate(utcInstant, config ?? DefaultConfig());

    /// <summary>Today's business day, as the product resolves it now.</summary>
    public static DateOnly Today(ShopConfiguration? config = null) => Of(DateTime.UtcNow, config);
}
