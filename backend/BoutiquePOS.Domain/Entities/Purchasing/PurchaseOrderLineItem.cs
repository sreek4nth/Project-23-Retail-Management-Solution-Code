using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Catalog;
namespace BoutiquePOS.Domain.Entities.Purchasing;
public class PurchaseOrderLineItem : TenantAwareEntity
{
    public Guid PurchaseOrderId { get; set; }
    public Guid ProductVariantId { get; set; }
    public decimal OrderedQuantity { get; set; }
    public decimal ExpectedCostPrice { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public decimal LineTotal { get; set; }
    public PurchaseOrder PurchaseOrder { get; set; } = null!;
    public ProductVariant ProductVariant { get; set; } = null!;
    public ICollection<GoodsReceiptLineItem> GoodsReceiptLineItems { get; set; } = new List<GoodsReceiptLineItem>();
}
