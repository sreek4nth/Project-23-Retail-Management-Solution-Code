using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Purchasing;

public class PurchaseReturnLineItem : TenantAwareEntity
{
    public Guid PurchaseReturnId { get; set; }
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public Guid? GoodsReceiptLineItemId { get; set; }
    public decimal ReturnedQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal CostValue { get; set; }
    public bool IsEstimated { get; set; }
    public string? EstimatedReason { get; set; }

    public PurchaseReturn PurchaseReturn { get; set; } = null!;
}
