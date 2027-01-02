namespace BoutiquePOS.Application.Features.Inventory.GetCurrentStock;

public class GetCurrentStock_Response
{
    public Guid InventoryStockId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    // ENH-31: category and brand, so the Current Stock page can filter and total by them.
    public Guid CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public Guid? BrandId { get; set; }
    public string? BrandName { get; set; }
    public decimal QuantityOnHand { get; set; }
    // W2 slice 3: null when the user may not see cost (GAP-W1-024).
    public decimal? CostPrice { get; set; }
    public decimal? InventoryValue { get; set; }
    public DateTime LastUpdatedAt { get; set; }
}