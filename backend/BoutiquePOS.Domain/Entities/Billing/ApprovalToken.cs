using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Billing;

/// <summary>
/// C4 DEC-06: single-use, time-limited approval token issued by a manager when
/// a cashier requests approval for a discount, bill discrepancy, purchase return,
/// damaged-stock write-off, or other PIN-gated operation.
///
/// Generalizes C3's ManagerApprovalToken. The token's Purpose determines what
/// operation it authorizes; ReferenceEntityType + ReferenceEntityId bind it to
/// the specific entity that was approved (a Sale, a SupplierBillLineItem, etc.).
///
/// Lifecycle:
///   IssuedAt           - when VerifyManagerPin_Handler returned the token
///   ExpiresAt          - IssuedAt + 60 seconds (approval window)
///   ConsumedAt         - set when the approved operation posts; unusable after
///   ReferenceEntityId  - the entity this approved; null until consumed
///
/// Consumption is idempotent-safe: if the consuming transaction rolls back,
/// ConsumedAt is also rolled back (same transaction). If posting succeeds, the
/// token is permanently marked used and cannot be replayed.
/// </summary>
public class ApprovalToken : TenantAwareEntity
{
    /// <summary>The cashier who requested approval. The token is bound to this user.</summary>
    public Guid CashierUserId { get; set; }

    /// <summary>The manager whose PIN was verified.</summary>
    public Guid ManagerUserId { get; set; }

    /// <summary>What operation this token authorizes (SaleDiscount, BillDiscrepancy, etc.).</summary>
    public ApprovalPurpose Purpose { get; set; }

    public DateTime IssuedAt { get; set; }
    public DateTime ExpiresAt { get; set; }

    /// <summary>Null until the token is consumed by the approved operation.</summary>
    public DateTime? ConsumedAt { get; set; }

    /// <summary>
    /// C4 NEW-4: set when an expired, never-consumed token is replaced by a new issuance
    /// for the same reference entity. Superseded tokens are retained for audit and are
    /// excluded from the one-active-token-per-entity unique index.
    /// </summary>
    public DateTime? SupersededAt { get; set; }

    /// <summary>
    /// Type discriminator for ReferenceEntityId. "Sale" for sale-discount tokens,
    /// "SupplierBillLineItem" for bill-discrepancy approvals, etc. Null until consumed.
    /// </summary>
    public string? ReferenceEntityType { get; set; }

    /// <summary>The entity this token approved. Null until consumed.</summary>
    public Guid? ReferenceEntityId { get; set; }

    /// <summary>
    /// SHA-256 hex of the purpose-prefixed canonical financial payload the manager
    /// approved. Input is "Purpose|" + canonical(payload) - the prefix prevents a
    /// token for one purpose being replayed for another even if the payload bytes
    /// happen to collide. See C4 ADR 003 §6.
    /// </summary>
    public string? ApprovedPayloadHash { get; set; }
}
