using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Purchasing;

/// <summary>
/// Phase 9 — A single receiving event against an approved purchase order.
/// A PO may have multiple partial goods receipts. Each receipt is immutable once posted —
/// it writes directly to InventoryStock and InventoryLedger in the same transaction it is created in.
/// </summary>
public class GoodsReceipt : TenantAwareEntity
{
    public Guid PurchaseOrderId { get; set; }

    /// <summary>Human-readable code auto-generated at creation (e.g. GRN-001). Unique per tenant.</summary>
    public string ReceiptNumber { get; set; } = string.Empty;

    public DateOnly ReceivedDate { get; set; }

    public Guid ReceivedByUserId { get; set; }

    public string? Remarks { get; set; }

    // Navigation
    public PurchaseOrder PurchaseOrder { get; set; } = null!;
    public ICollection<GoodsReceiptLineItem> LineItems { get; set; } = new List<GoodsReceiptLineItem>();
}
