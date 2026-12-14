using BoutiquePOS.Domain.Entities.Shifts;

namespace BoutiquePOS.Domain.Common;

/// <summary>
/// C4 Phase E: single source of truth for "which business day does this UTC
/// timestamp belong to?" (ADR 005 D2, D5).
///
/// The business date is (local timestamp - cutoff) truncated to a date. So for
/// a cutoff of 04:00 Asia/Kolkata:
///   2026-11-17 02:00 IST -> 2026-11-16
///   2026-11-17 04:00 IST -> 2026-11-17
///   2026-11-17 23:59 IST -> 2026-11-17
///   2026-11-18 03:59 IST -> 2026-11-17
///
/// The cutoff and timezone come from ShopConfiguration, so a shop that changes
/// its cutoff sees the new cutoff applied to future timestamps only. Stamping
/// is one-way (D2): a stamped BusinessDate is never recomputed, so a cutoff
/// change cannot rewrite history.
///
/// All Phase E handlers that need a business date MUST call this. No handler
/// computes its own business date.
/// </summary>
public static class BusinessDayResolver
{
    /// <summary>
    /// Resolve the business date for a UTC instant given the shop's cutoff
    /// and timezone. Throws if the timezone id is not a valid IANA id.
    /// </summary>
    public static DateOnly GetBusinessDate(DateTime utcInstant, ShopConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);

        // Treat unspecified as UTC (the DB stores DateTime with time zone and
        // returns Kind=Utc; but callers may pass DateTime.UtcNow which is Utc).
        if (utcInstant.Kind == DateTimeKind.Local)
        {
            utcInstant = utcInstant.ToUniversalTime();
        }
        else if (utcInstant.Kind == DateTimeKind.Unspecified)
        {
            utcInstant = DateTime.SpecifyKind(utcInstant, DateTimeKind.Utc);
        }

        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(config.TimezoneId);
        }
        catch (TimeZoneNotFoundException ex)
        {
            throw new ArgumentException(
                $"Invalid TimezoneId on ShopConfiguration: '{config.TimezoneId}'", nameof(config), ex);
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(utcInstant, tz);
        var adjusted = local - config.BusinessDayCutoffLocal;
        return DateOnly.FromDateTime(adjusted);
    }
}