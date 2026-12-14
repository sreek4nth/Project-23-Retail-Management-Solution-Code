// BoutiquePOS.Application/Features/Reports/Inventory/GetStockMovementSummary_Response.cs
// Phase 6 - Per-variant movement summary: stock-in, adjustments, sales, returns.

namespace BoutiquePOS.Application.Features.Reports.Inventory;

public class StockMovementSummaryResponse
{
    public DateOnly? FromDate { get; init; }
    public DateOnly? ToDate   { get; init; }
    public IReadOnlyList<StockMovementSummaryItem> Items { get; init; }
        = Array.Empty<StockMovementSummaryItem>();
}

public class StockMovementSummaryItem
{
    public string  ProductVariantId { get; init; } = string.Empty;
    public string  ProductName      { get; init; } = string.Empty;
    public string  Sku              { get; init; } = string.Empty;
    public string? Size             { get; init; }
    public string? Color            { get; init; }
    public string  CategoryName     { get; init; } = string.Empty;

    public decimal CurrentStockOnHand { get; init; }

    // -- Movement columns for the period -------------------------------------
    public decimal UnitsStockIn       { get; init; }   // StockEntry additions
    public decimal UnitsAdjusted      { get; init; }   // net of all StockAdjustment entries
    public decimal UnitsSoldOut       { get; init; }   // sales deductions
    public decimal UnitsReturnedIn    { get; init; }   // return reversals (stock back)
    public decimal NetMovement        { get; init; }   // In + Adjusted - SoldOut + ReturnedIn
}
