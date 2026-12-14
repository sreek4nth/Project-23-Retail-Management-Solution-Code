// BoutiquePOS.Application/Features/Reports/Products/GetProductAnalytics_Response.cs
// Phase 6 - Product and category performance response DTOs.

namespace BoutiquePOS.Application.Features.Reports.Products;

public class ProductAnalyticsResponse
{
    public DateOnly FromDate { get; init; }
    public DateOnly ToDate   { get; init; }

    public IReadOnlyList<ProductPerformanceItem> TopProducts   { get; init; }
        = Array.Empty<ProductPerformanceItem>();

    public IReadOnlyList<ProductPerformanceItem> SlowProducts  { get; init; }
        = Array.Empty<ProductPerformanceItem>();

    public IReadOnlyList<CategoryPerformanceItem> CategoryPerformance { get; init; }
        = Array.Empty<CategoryPerformanceItem>();

    public IReadOnlyList<VariantPerformanceItem> VariantPerformance { get; init; }
        = Array.Empty<VariantPerformanceItem>();
}

public class ProductPerformanceItem
{
    public string  ProductId   { get; init; } = string.Empty;
    public string  ProductName { get; init; } = string.Empty;
    public string  ProductCode { get; init; } = string.Empty;
    public string  CategoryName{ get; init; } = string.Empty;

    public decimal UnitsSold        { get; init; }
    public decimal UnitsReturned    { get; init; }
    public decimal NetUnitsSold     { get; init; }   // UnitsSold - UnitsReturned
    public decimal GrossRevenue     { get; init; }
    public decimal ReturnValue      { get; init; }
    public decimal NetRevenue       { get; init; }
    public decimal RevenueSharePct  { get; init; }   // % of total period revenue
}

public class CategoryPerformanceItem
{
    public string  CategoryId   { get; init; } = string.Empty;
    public string  CategoryName { get; init; } = string.Empty;
    public int     ProductCount { get; init; }
    public decimal UnitsSold    { get; init; }
    public decimal GrossRevenue { get; init; }
    public decimal NetRevenue   { get; init; }
    public decimal RevenueSharePct { get; init; }
}

public class VariantPerformanceItem
{
    public string  ProductVariantId { get; init; } = string.Empty;
    public string  ProductName      { get; init; } = string.Empty;
    public string  Sku              { get; init; } = string.Empty;
    public string? Size             { get; init; }
    public string? Color            { get; init; }
    public decimal UnitsSold        { get; init; }
    public decimal NetUnitsSold     { get; init; }
    public decimal NetRevenue       { get; init; }
}