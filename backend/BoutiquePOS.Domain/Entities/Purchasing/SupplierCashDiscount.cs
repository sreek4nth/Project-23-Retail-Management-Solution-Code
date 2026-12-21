using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Purchasing;

// W3 slice 4 (NR-12, NR-17; check W3-02): a cash discount the supplier allows later on a posted bill.
// It reduces the amount owed once (supplier ledger "CashDiscount"); the bill itself never changes.
// At most one posted (not reversed) cash discount per bill; a reversal adds the amount back once
// ("CashDiscountReversal") and keeps the history. How a cash discount is costed is DEC-04f: it does
// not change stock cost.
public enum SupplierCashDiscountStatus
{
    Posted,
    Reversed,
}

public class SupplierCashDiscount : TenantAwareEntity
{
    public Guid SupplierId { get; set; }
    public Guid SupplierBillId { get; set; }
    public DateOnly DiscountDate { get; set; }
    public decimal Amount { get; set; }
    /// <summary>True when the discount date is on or before the cash-discount date frozen on the bill.</summary>
    public bool WithinTerms { get; set; }
    public string? Reference { get; set; }
    public SupplierCashDiscountStatus Status { get; set; } = SupplierCashDiscountStatus.Posted;
    public Guid PostedByUserId { get; set; }
    public DateTime PostedAt { get; set; }
    public Guid? ReversedByUserId { get; set; }
    public DateTime? ReversedAt { get; set; }
    public string? ReversalReason { get; set; }
}
