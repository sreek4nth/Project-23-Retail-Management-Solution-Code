// BoutiquePOS.Application/Features/Reports/Dashboard/GetDashboardSummary_Response.cs
// Phase 6 — Extended dashboard KPIs. No fake values — all sourced from persisted data.

namespace BoutiquePOS.Application.Features.Reports.Dashboard;

public class DashboardSummaryResponse
{
    // ── Product & customer counts ────────────────────────────────────────────
    public int TotalActiveProducts { get; init; }
    public int TotalActiveCustomers { get; init; }

    // ── Sales figures (IST-aware) ────────────────────────────────────────────
    public decimal TodaySales       { get; init; }
    public int     TodayInvoiceCount { get; init; }

    public decimal WeekSales        { get; init; }
    public int     WeekInvoiceCount  { get; init; }

    public decimal MonthSales       { get; init; }
    public int     MonthInvoiceCount { get; init; }

    // ── Inventory health ─────────────────────────────────────────────────────
    public int LowStockAlertCount { get; init; }

    // ── Return impact (current month) ───────────────────────────────────────
    public int     MonthReturnCount { get; init; }
    public decimal MonthReturnValue { get; init; }

    // ── Net sales this month (gross − returns) ───────────────────────────────
    public decimal MonthNetSales { get; init; }

    // W5.1-0a (GAP-W5-001): true when the sales and return figures cover only the user's granted shops.
    public bool LimitedToYourShops { get; init; }
}