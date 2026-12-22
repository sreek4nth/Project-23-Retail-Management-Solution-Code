using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Customer;

/// <summary>
/// C4 Phase D - a collection against a customer's receivable (money received).
/// PaymentMode is Cash, UPI, or Card. StoreCredit is not a collection tender -
/// store credit is a liability, not money received. See C4 ADR 004 D7, D8, D10.
/// Invariant: AppliedAmount + UnappliedAmount = Amount.
/// Reversal creates a compensating CustomerLedger row; this row is marked
/// ReversedAt and never deleted.
/// </summary>
public class CustomerCollection : TenantAwareEntity
{
    public Guid CustomerId { get; set; }

    // W4 slice 1 (NR-16, NR-17; W4-01/W4-02): the shop and legal entity whose books this row belongs to.
    // Set on posting (see FinanceBooks); null only for a group that has no shops (single-store C4 behaviour).
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public decimal Amount { get; set; }
    public decimal AppliedAmount { get; set; }
    public decimal UnappliedAmount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? ReferenceNumber { get; set; }
    public DateTime CollectedAt { get; set; } = DateTime.UtcNow;
    public Guid CollectedByUserId { get; set; }

    /// <summary>
    /// C4 P0-6: the collecting user's open shift. Required for Cash collections;
    /// stamped when available otherwise. Null for pre-P0-6 rows.
    /// </summary>
    public Guid? ShiftId { get; set; }

    /// <summary>
    /// Client-supplied idempotency key. Unique per tenant when non-null.
    /// Prevents duplicate entry from client retries. See C4 ADR 004 5.6.
    /// </summary>
    public Guid? IdempotencyKey { get; set; }

    public DateTime? ReversedAt { get; set; }
    public Guid? ReversedByUserId { get; set; }

    /// <summary>
    /// The ApprovalToken (Purpose = CollectionReversal) that authorized the reversal.
    /// Null until reversed. See C4 ADR 004 D8, D11.
    /// </summary>
    public Guid? ReversalApprovalTokenId { get; set; }

    public BoutiquePOS.Domain.Entities.Customer.Customer Customer { get; set; } = null!;
    public ICollection<CustomerCollectionAllocation> Allocations { get; set; } = new List<CustomerCollectionAllocation>();
    public BoutiquePOS.Domain.Entities.Billing.ApprovalToken? ReversalApprovalToken { get; set; }
}