using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Returns;

/// <summary>
/// Records a refund issued against a SaleReturn.
/// C4 P0-3: one RefundTransaction per settled RefundReservation; legacy whole-return
/// refunds (RefundReservationId NULL) remain at most one per SaleReturn.
/// No external payment gateway integration in Phase 5.
/// Phase 5.
/// </summary>
public class RefundTransaction : TenantAwareEntity
{
    public Guid SaleReturnId { get; set; }

    /// <summary>
    /// C4 Phase B - the specific reservation this refund settles. Nullable
    /// for pre-C4 rows where RefundTransaction was whole-return. New rows
    /// created by SettleRefund_Handler always set this. See ADR 002 Amendment 1.
    /// </summary>
    public Guid? RefundReservationId { get; set; }

    /// <summary>
    /// Cash, UPI, or StoreCredit.
    /// Card refunds are not supported in Phase 5 — processed manually outside the system.
    /// </summary>
    public PaymentMode RefundMode { get; set; }

    public decimal RefundAmount { get; set; }

    /// <summary>Transaction/reference number for UPI refunds. Not required for Cash or StoreCredit.</summary>
    public string? ReferenceNumber { get; set; }

    public Guid ProcessedByUserId { get; set; }

    /// <summary>
    /// C4 P0-6: the processing user's open shift. Required for Cash refunds (the
    /// cash leaves that drawer); stamped when available otherwise. Null for
    /// pre-P0-6 rows.
    /// </summary>
    public Guid? ShiftId { get; set; }

    public DateTime RefundedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// C4 P1-E: whether this refund attempt represents money that has actually
    /// left the shop (or store credit actually issued), independent of the
    /// parent RefundReservation.State. Cash/StoreCredit are Confirmed at
    /// creation (set by RecordRefund_Handler). UPI starts PendingConfirmation;
    /// a manager later confirms or fails it via ConfirmUpiRefund_Handler after
    /// independently verifying the external payment. See
    /// docs/c4/C4_ADR_002_Refund_Reservation_Model.md (P1-E note) and
    /// RefundConfirmationStatus.
    /// </summary>
    public RefundConfirmationStatus ConfirmationStatus { get; set; } = RefundConfirmationStatus.Confirmed;

    /// <summary>When ConfirmationStatus became Confirmed or FailedConfirmation. Null while PendingConfirmation.</summary>
    public DateTime? ConfirmedAt { get; set; }

    /// <summary>
    /// Who set ConfirmationStatus to its current terminal value. For Cash/StoreCredit
    /// this is the same user as ProcessedByUserId (confirmed by construction). For UPI
    /// this is the manager who verified (or failed to verify) the external payment.
    /// </summary>
    public Guid? ConfirmedByUserId { get; set; }

    /// <summary>
    /// Free-text note captured when a manager confirms or fails a PendingConfirmation
    /// UPI refund (mandatory audit trail - see ADR 002 P1-E note). Null for Cash/StoreCredit.
    /// </summary>
    public string? ConfirmationNote { get; set; }

    // Navigation
    public SaleReturn SaleReturn { get; set; } = null!;
    public RefundReservation? RefundReservation { get; set; }
}
