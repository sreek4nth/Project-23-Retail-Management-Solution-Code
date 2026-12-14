// BoutiquePOS.Application/Features/Reports/Sales/GetSalesReport_Response.cs
// Phase 6 — Sales report shape covering all Phase 6.2 deliverables.

namespace BoutiquePOS.Application.Features.Reports.Sales;

public class SalesReportResponse
{
    // ── Report metadata ───────────────────────────────────────────────────────
    public DateOnly FromDate { get; init; }
    public DateOnly ToDate   { get; init; }
    public string   GroupBy  { get; init; } = "Daily";

    // ── Top-level aggregates ──────────────────────────────────────────────────
    public int     InvoiceCount   { get; init; }
    public decimal GrossRevenue   { get; init; }   // sum of GrandTotal (before returns)
    public decimal TotalDiscount  { get; init; }   // sum of TotalDiscountAmount
    public decimal TotalTax       { get; init; }   // sum of TotalTaxAmount
    public decimal ReturnValue    { get; init; }   // sum of refunds/return amounts
    public int     ReturnCount    { get; init; }
    public decimal NetSales       { get; init; }   // GrossRevenue − ReturnValue

    // ── Payment mode split ────────────────────────────────────────────────────
    public IReadOnlyList<PaymentModeSplitDto> PaymentSplit { get; init; }
        = Array.Empty<PaymentModeSplitDto>();

    // ── Period breakdown rows ─────────────────────────────────────────────────
    public IReadOnlyList<SalesReportPeriodRow> PeriodBreakdown { get; init; }
        = Array.Empty<SalesReportPeriodRow>();
}

public class PaymentModeSplitDto
{
    public string  PaymentMode { get; init; } = string.Empty;
    public int     Count       { get; init; }
    public decimal Amount      { get; init; }
}

public class SalesReportPeriodRow
{
    public string  PeriodLabel    { get; init; } = string.Empty;  // "2026-06-26" / "Jun 2026"
    public int     InvoiceCount   { get; init; }
    public decimal GrossRevenue   { get; init; }
    public decimal TotalDiscount  { get; init; }
    public decimal TotalTax       { get; init; }
    public decimal ReturnValue    { get; init; }
    public decimal NetSales       { get; init; }
}