using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Purchasing;

/// <summary>
/// Phase 9 — Purchase order header.
/// Aggregate root for a controlled purchasing workflow: Draft -> Submitted -> Approved ->
/// received (partially/fully, via GoodsReceipt) -> Closed, or cancelled before any receipt.
/// </summary>
public class PurchaseOrder : TenantAwareEntity
{
    /// <summary>Human-readable code auto-generated at creation (e.g. PO-001). Unique per tenant.</summary>
    public string PoNumber { get; set; } = string.Empty;

    public Guid SupplierId { get; set; }

    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;

    public DateOnly OrderDate { get; set; }

    public DateOnly? ExpectedDeliveryDate { get; set; }

    public string? Remarks { get; set; }

    /// <summary>Sum of (OrderedQuantity x ExpectedCostPrice) across all line items. Recalculated on create/update.</summary>
    public decimal TotalExpectedCost { get; set; }

    public Guid CreatedByUserId { get; set; }

    public Guid? SubmittedByUserId { get; set; }
    public DateTime? SubmittedAt { get; set; }

    public Guid? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }

    public Guid? CancelledByUserId { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancellationReason { get; set; }

    public DateTime? ClosedAt { get; set; }

    // W3 slice 2 (NR-11): true for the order made by a direct purchase (bought and billed at once,
    // without a separate order). It is created approved, received and billed in one posting.
    public bool IsDirectPurchase { get; set; }

    // Navigation
    public Supplier.Supplier Supplier { get; set; } = null!;
    public ICollection<PurchaseOrderLineItem> LineItems { get; set; } = new List<PurchaseOrderLineItem>();
    public ICollection<GoodsReceipt> GoodsReceipts { get; set; } = new List<GoodsReceipt>();
}
