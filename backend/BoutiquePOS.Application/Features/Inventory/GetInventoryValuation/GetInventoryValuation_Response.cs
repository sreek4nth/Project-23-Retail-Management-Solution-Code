namespace BoutiquePOS.Application.Features.Inventory.GetInventoryValuation;

public class GetInventoryValuation_Response
{
    public decimal TotalInventoryValue { get; set; }
    public int TotalSkus { get; set; }
    public decimal TotalUnits { get; set; }
    public List<ValuationLineItem> LineItems { get; set; } = new();
}

public class ValuationLineItem
{
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal QuantityOnHand { get; set; }
    public decimal CostPrice { get; set; }
    public decimal LineValue { get; set; }
}