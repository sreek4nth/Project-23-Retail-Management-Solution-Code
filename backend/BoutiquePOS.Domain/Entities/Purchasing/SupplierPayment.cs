using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Purchasing;

public class SupplierPayment : TenantAwareEntity
{
    public Guid SupplierId { get; set; }

    // W4 slice 1 (NR-16, NR-17; W4-01/W4-02): the shop and legal entity whose books this row belongs to.
    // Set on posting (see FinanceBooks); null only for a group that has no shops (single-store C4 behaviour).
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? Reference { get; set; }
    public string? Remarks { get; set; }
    public DateTime PostedAt { get; set; } = DateTime.UtcNow;
    public Guid PostedByUserId { get; set; }

    // C4 P0-6: the posting user's open shift. Required for Cash payments (paid
    // out of that drawer); stamped when available otherwise. Null for pre-P0-6 rows.
    public Guid? ShiftId { get; set; }

    // W4 slice 3 (NR-17; G-19): a payment is reversed once, with a reason; its bill allocations are reversed too.
    public DateTime? ReversedAt { get; set; }
    public Guid? ReversedByUserId { get; set; }
    public string? ReversalReason { get; set; }

    public Supplier.Supplier Supplier { get; set; } = null!;
}

/// <summary>
/// W4 slice 3 (NR-17; W4-02; G-19): which posted supplier bill a payment pays, and how much. A payment never
/// pays more than is open on a bill; reversing the payment stamps ReversedAt here (rows are never deleted).
/// </summary>
public class SupplierPaymentAllocation : TenantAwareEntity
{
    public Guid SupplierPaymentId { get; set; }
    public Guid SupplierBillId { get; set; }
    public decimal Amount { get; set; }
    public DateTime? ReversedAt { get; set; }
}
