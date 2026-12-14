namespace BoutiquePOS.Application.Features.Inventory.LowStockConfiguration;

public class GetLowStockConfig_Response
{
    public Guid Id { get; set; }
    public Guid ProductVariantId { get; set; }
    public int ThresholdQuantity { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
