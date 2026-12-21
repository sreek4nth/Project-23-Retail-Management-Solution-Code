using BoutiquePOS.Domain.Common;
namespace BoutiquePOS.Domain.Entities.Purchasing;
public class GoodsReceiptLineItem : TenantAwareEntity
{
    public Guid GoodsReceiptId { get; set; }
    public Guid PurchaseOrderLineItemId { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal ActualCostPrice { get; set; }
    // W3 slice 3 (NR-12, check W3-01): free units received with the paid units (base unit). They add
    // stock; their cost follows the purchase.free_goods_cost setting (DEC-04a).
    public decimal FreeQuantity { get; set; }
    public string? QualityRemarks { get; set; }

    // W2 slice 4b (GAP-W1-026): the receipt in the unit the PO line was ordered in (for example
    // 3 BOX), using the factor saved on the PO line. Null when the PO line is in the base unit or the
    // received quantity is not a whole number of that unit. ReceivedQuantity stays the base quantity.
    public string? EnteredUnitCode { get; set; }
    public decimal? EnteredUnitFactor { get; set; }
    public decimal? EnteredQuantity { get; set; }
    public GoodsReceipt GoodsReceipt { get; set; } = null!;
    public PurchaseOrderLineItem PurchaseOrderLineItem { get; set; } = null!;
}
