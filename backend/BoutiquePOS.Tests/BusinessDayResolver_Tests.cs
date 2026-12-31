using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using Xunit;

namespace BoutiquePOS.Tests;

/// <summary>
/// C4 Phase E: BusinessDayResolver unit tests (ADR 005 D2, D5).
/// All test instants are UTC; expected results are business dates in the
/// shop's configured timezone and cutoff.
/// </summary>
public class BusinessDayResolver_Tests
{
    private static ShopConfiguration DefaultConfig() => new()
    {
        TimezoneId = "Asia/Kolkata",
        BusinessDayCutoffLocal = new TimeSpan(4, 0, 0),
        CashierCashVarianceLimit = 100.00m
    };

    [Fact]
    public void Afternoon_IST_Resolves_To_Today()
    {
        // 2026-11-17 14:00 IST = 2026-11-17 08:30 UTC
        var utc = new DateTime(2026, 11, 17, 8, 30, 0, DateTimeKind.Utc);
        var result = BusinessDayResolver.GetBusinessDate(utc, DefaultConfig());
        Assert.Equal(new DateOnly(2026, 11, 17), result);
    }

    [Fact]
    public void Before_Cutoff_IST_Resolves_To_Yesterday()
    {
        // 2026-11-17 02:00 IST = 2026-11-16 20:30 UTC. Before the 04:00 cutoff,
        // so belongs to business day 2026-11-16.
        var utc = new DateTime(2026, 11, 16, 20, 30, 0, DateTimeKind.Utc);
        var result = BusinessDayResolver.GetBusinessDate(utc, DefaultConfig());
        Assert.Equal(new DateOnly(2026, 11, 16), result);
    }

    [Fact]
    public void At_Exactly_Cutoff_IST_Resolves_To_Today()
    {
        // 2026-11-17 04:00:00 IST = 2026-11-16 22:30 UTC. At cutoff, the
        // business day rolls over, so 2026-11-17.
        var utc = new DateTime(2026, 11, 16, 22, 30, 0, DateTimeKind.Utc);
        var result = BusinessDayResolver.GetBusinessDate(utc, DefaultConfig());
        Assert.Equal(new DateOnly(2026, 11, 17), result);
    }

    [Fact]
    public void One_Second_Before_Cutoff_Resolves_To_Yesterday()
    {
        // 2026-11-17 03:59:59 IST = 2026-11-16 22:29:59 UTC.
        var utc = new DateTime(2026, 11, 16, 22, 29, 59, DateTimeKind.Utc);
        var result = BusinessDayResolver.GetBusinessDate(utc, DefaultConfig());
        Assert.Equal(new DateOnly(2026, 11, 16), result);
    }

    [Fact]
    public void Midnight_Cutoff_Matches_Calendar_Date()
    {
        var config = new ShopConfiguration
        {
            TimezoneId = "Asia/Kolkata",
            BusinessDayCutoffLocal = TimeSpan.Zero,
            CashierCashVarianceLimit = 100.00m
        };
        // 2026-11-17 05:00 IST = 2026-11-16 23:30 UTC. With cutoff 00:00,
        // the business day is 2026-11-17.
        var utc = new DateTime(2026, 11, 16, 23, 30, 0, DateTimeKind.Utc);
        var result = BusinessDayResolver.GetBusinessDate(utc, config);
        Assert.Equal(new DateOnly(2026, 11, 17), result);
    }

    [Fact]
    public void Invalid_Timezone_Throws()
    {
        var config = new ShopConfiguration
        {
            TimezoneId = "Not/A/Zone",
            BusinessDayCutoffLocal = new TimeSpan(4, 0, 0),
            CashierCashVarianceLimit = 100.00m
        };
        var utc = new DateTime(2026, 11, 17, 8, 30, 0, DateTimeKind.Utc);
        Assert.Throws<ArgumentException>(() => BusinessDayResolver.GetBusinessDate(utc, config));
    }

    [Fact]
    public void Unspecified_Kind_Treated_As_Utc()
    {
        // Unspecified kind should be treated as UTC. Same instant as the
        // Afternoon_IST test, just without Kind=Utc.
        var utc = new DateTime(2026, 11, 17, 8, 30, 0, DateTimeKind.Unspecified);
        var result = BusinessDayResolver.GetBusinessDate(utc, DefaultConfig());
        Assert.Equal(new DateOnly(2026, 11, 17), result);
    }

    // GAP-W7-005: the 04:00-05:30 IST window (22:30-00:00 UTC). Here the UTC calendar
    // date is still yesterday while the shop's business day is already today. Tests
    // must take "today" from TestBusinessDay, never from the UTC date.
    [Theory]
    [InlineData(2026, 12, 30, 22, 29, 59, 2026, 12, 30, true)]   // 03:59:59 IST: before cutoff, both 30 Dec
    [InlineData(2026, 12, 30, 22, 30, 0, 2026, 12, 31, false)]   // 04:00:00 IST: business day 31, UTC date 30
    [InlineData(2026, 12, 30, 23, 0, 0, 2026, 12, 31, false)]    // 04:30:00 IST (the P5b failed run)
    [InlineData(2026, 12, 30, 23, 59, 59, 2026, 12, 31, false)]  // 05:29:59 IST: last second of the window
    [InlineData(2026, 12, 31, 0, 0, 0, 2026, 12, 31, true)]      // 05:30:00 IST: UTC date catches up
    public void EarlyMorningWindow_BusinessDay_vs_UtcDate(
        int y, int mo, int d, int h, int mi, int s, int by, int bmo, int bd, bool utcDateMatches)
    {
        var utc = new DateTime(y, mo, d, h, mi, s, DateTimeKind.Utc);
        var expected = new DateOnly(by, bmo, bd);

        Assert.Equal(expected, BusinessDayResolver.GetBusinessDate(utc, DefaultConfig()));
        Assert.Equal(expected, TestBusinessDay.Of(utc));   // the test helper resolves exactly like the product
        Assert.Equal(utcDateMatches, DateOnly.FromDateTime(utc) == expected);
    }

    [Fact]
    public void TestBusinessDay_DefaultConfig_IsTheProductDefault()
    {
        var c = TestBusinessDay.DefaultConfig();
        Assert.Equal("Asia/Kolkata", c.TimezoneId);
        Assert.Equal(new TimeSpan(4, 0, 0), c.BusinessDayCutoffLocal);
    }
}
