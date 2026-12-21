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
    public decimal QuantityOnHand { get; set; }
    // W2 slice 3: null when the user may not see cost (GAP-W1-024).
    public decimal? CostPrice { get; set; }
    public decimal? InventoryValue { get; set; }
    public DateTime LastUpdatedAt { get; set; }
}