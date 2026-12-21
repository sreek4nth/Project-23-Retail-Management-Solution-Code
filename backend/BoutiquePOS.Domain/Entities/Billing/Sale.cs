using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Billing;

/// <summary>
/// The finalized billing transaction. Created only by CompleteSale_Handler,
/// always together with its SaleItems, Payment, and Invoice in one atomic save.
/// There is no "draft" or "in progress" Sale ? the cart lives entirely client-side
/// until the cashier submits it here.
/// Phase 4: CustomerId nullable FK added. CustomerReference retained for walk-in backwards compat.
/// </summary>
public class Sale : TenantAwareEntity
{
    public Guid CashierUserId { get; set; }

    // C4 P0-6: the cashier's open shift at posting time. Required when any tender
    // is Cash (cash must be counted against a drawer); stamped when available for
    // non-cash sales. Null only for rows posted before the P0-6 migration or for
    // non-cash sales taken without an open shift.
    public Guid? ShiftId { get; set; }

    // W2 slice 2a (GAP-W1-021): shop and counter of the shift the sale was posted in,
    // set by the server. Null on sales posted before shops were used.
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }

    // C4 P0-5 (DEC-06 #7): set when the whole sale was voided (see SaleVoid).
    // Voided sales are excluded from sales, tax, margin and cash figures; the
    // row itself is kept for audit and the invoice number is never reused.
    public DateTime? VoidedAt { get; set; }

    // Phase 4 ? optional link to a Customer profile
    public Guid? CustomerId { get; set; }
    public Customer.Customer? Customer { get; set; }

    /// <summary>Free-text reference (e.g. phone number) for walk-in customers. Retained from Phase 3.</summary>
    public string? CustomerReference { get; set; }

    public decimal SubTotal { get; set; }
    public decimal ItemDiscountTotal { get; set; }
    public DiscountType? InvoiceDiscountType { get; set; }
    public decimal? InvoiceDiscountValue { get; set; }
    public decimal InvoiceDiscountAmount { get; set; }

    // C3 DEC-06: when any discount on this sale exceeded the cashier threshold
    // (>10% percentage), this points at the manager-approval token that
    // authorised the sale. Null when no approval was required.
    public Guid? ManagerApprovalId { get; set; }

    // C4 Phase D: when this is a credit sale that required an over-limit exception,
    // this points at the ApprovalToken (Purpose = CreditLimitException) that authorized it.
    // Null for ordinary credit sales (within limit) and non-credit sales. See C4 ADR 004 D4.
    public Guid? CreditApprovalId { get; set; }
    public decimal TaxableTotal { get; set; }
    public decimal GstTotal { get; set; }
    public decimal GrandTotal { get; set; }

    public ICollection<SaleItem> Items { get; set; } = new List<SaleItem>();
    public Payment? Payment { get; set; }
    public Invoice? Invoice { get; set; }
}
