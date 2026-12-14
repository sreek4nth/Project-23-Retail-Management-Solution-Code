using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.GoodsReceipts.Create;

public class GoodsReceipt_LineResult_Dto
{
    public Guid PurchaseOrderLineItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public int ReceivedQuantity { get; set; }
    public decimal ActualCostPrice { get; set; }
    public int UpdatedQuantityOnHand { get; set; }
}

public class GoodsReceipt_Create_Response
{
    public Guid GoodsReceiptId { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;

    /// <summary>The purchase order's status after this receipt was posted (Approved, or Closed if fully received).</summary>
    public PurchaseOrderStatus PurchaseOrderStatusAfterReceipt { get; set; }

    public DateOnly ReceivedDate { get; set; }
    public List<GoodsReceipt_LineResult_Dto> LineItems { get; set; } = new();
    public DateTime CreatedAt { get; set; }
}
