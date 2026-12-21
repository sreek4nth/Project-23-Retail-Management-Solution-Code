using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Inventory;
using MediatR;

namespace BoutiquePOS.Application.Features.GoodsReceipts.Create;

public class GoodsReceipt_Create_Command : IRequest<Result<GoodsReceipt_Create_Response>>
{
    // W3 slice 1: from the Idempotency-Key header; required (a retry replays, never adds stock twice).
    public string? OperationKey { get; set; }
    public Guid PurchaseOrderId { get; set; }
    public DateOnly ReceivedDate { get; set; }
    public string? Remarks { get; set; }
    // W3 slice 1 (GAP-W2-009): shop or godown receiving the goods; empty = the default place.
    public StockLocationKind? ReceivingKind { get; set; }
    public Guid? ReceivingLocationId { get; set; }
    public List<GoodsReceipt_LineItem_Dto> LineItems { get; set; } = new();
}

public class GoodsReceipt_LineItem_Dto
{
    public Guid PurchaseOrderLineItemId { get; set; }
    public int ReceivedQuantity { get; set; }
    // W3 slice 3: free units received with the paid units (base unit; default 0). Needs the
    // purchase.free_goods_cost setting (DEC-04a); refused while it is not set.
    public int FreeQuantity { get; set; }
    public decimal ActualCostPrice { get; set; }
    public string? QualityRemarks { get; set; }
}

// W3 slice 1: error codes (mapped to HTTP status by the controller).
public static class GoodsReceiptErrors
{
    public const string Invalid = "receipt_invalid";
    public const string NotFound = "purchase_order_not_found";
    public const string Forbidden = "stock_forbidden";
    public const string PlaceNotFound = "place_not_found";
    public const string KeyConflict = "operation_key_conflict";
    public const string CostingRuleMissing = "costing_rule_missing";   // W3 slice 3
}
