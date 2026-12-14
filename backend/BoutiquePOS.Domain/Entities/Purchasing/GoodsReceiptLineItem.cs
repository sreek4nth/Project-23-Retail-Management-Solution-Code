using BoutiquePOS.Domain.Common;
namespace BoutiquePOS.Domain.Entities.Purchasing;
public class GoodsReceiptLineItem : TenantAwareEntity
{
    public Guid GoodsReceiptId { get; set; }
    public Guid PurchaseOrderLineItemId { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal ActualCostPrice { get; set; }
    public string? QualityRemarks { get; set; }
    public GoodsReceipt GoodsReceipt { get; set; } = null!;
    public PurchaseOrderLineItem PurchaseOrderLineItem { get; set; } = null!;
}
