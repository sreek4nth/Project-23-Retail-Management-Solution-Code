using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Inventory;

// W4 slice 6 (NR-03, NR-09, NR-14, OPS-08; checks W4-01, W4-04): cross-shop delivery.
//
// A customer buys at Shop 1 (one tax invoice, one sale, one receivable if on credit). The goods are given out
// from Shop 2 (or one of its godowns). The delivery task links the invoice to the supplying place:
//   - creating it changes no stock and no money;
//   - when the supplying shop marks it Delivered, the goods leave the supplying place once, and the shop that
//     billed gets them back on its place count (the sale had already taken them from there). The company stock
//     is not changed again, no second sale is made and nothing is posted to any ledger;
//   - a failed attempt keeps the task Pending (recoverable) with the reason; it can be tried again or cancelled;
//   - only shops of the SAME legal entity: a delivery between two legal entities needs the counterpart document
//     between the entities, which is customer decision DEC-01, so it is refused until that is approved.
public enum DeliveryTaskState
{
    Pending = 1,
    Delivered = 2,
    Cancelled = 3,
}

public class DeliveryTask : TenantAwareEntity
{
    public string TaskNumber { get; set; } = string.Empty;
    public Guid SaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;

    public Guid IssuingShopId { get; set; }
    public Guid IssuingLegalEntityId { get; set; }

    public Guid SupplyingShopId { get; set; }
    public StockLocationKind SupplyingKind { get; set; }
    public Guid SupplyingLocationId { get; set; }

    public DeliveryTaskState State { get; set; } = DeliveryTaskState.Pending;

    // What the delivery staff need, and nothing else (no prices, no payment).
    public string? CustomerName { get; set; }
    public string? CustomerMobile { get; set; }
    public string? DeliveryAddress { get; set; }
    public string? Note { get; set; }

    public Guid CreatedByUserId { get; set; }
    public int FailedAttempts { get; set; }
    public string? LastFailureReason { get; set; }
    public DateTime? LastFailedAt { get; set; }

    public DateTime? DeliveredAt { get; set; }
    public Guid? DeliveredByUserId { get; set; }
    public string? ReceivedBy { get; set; }

    public DateTime? CancelledAt { get; set; }
    public Guid? CancelledByUserId { get; set; }
    public string? CancelReason { get; set; }

    public List<DeliveryTaskLine> Lines { get; set; } = new();
}

public class DeliveryTaskLine : TenantAwareEntity
{
    public Guid DeliveryTaskId { get; set; }
    public int LineNumber { get; set; }
    public Guid SaleItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal Quantity { get; set; }            // in the item's base unit, as the sale line
    public string? UnitCode { get; set; }            // unit shown on the bill, when it was not the base unit
}

/// <summary>Every step of a delivery task (created, attempt failed, delivered, cancelled), kept forever.</summary>
public class DeliveryTaskEvent : TenantAwareEntity
{
    public Guid DeliveryTaskId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string? Note { get; set; }
    public Guid ByUserId { get; set; }
    public DateTime At { get; set; }
}
