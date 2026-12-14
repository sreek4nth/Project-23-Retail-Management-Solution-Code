using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Inventory.StockAdjustment;

public class AdjustStock_Response
{
    public Guid AdjustmentId { get; set; }
    public Guid ProductVariantId { get; set; }
    public AdjustmentType AdjustmentType { get; set; }
    public int QuantityChange { get; set; }
    public int UpdatedQuantityOnHand { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime AdjustedAt { get; set; }
}
