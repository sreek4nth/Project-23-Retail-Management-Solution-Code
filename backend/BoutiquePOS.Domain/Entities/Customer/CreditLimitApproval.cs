using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Customer;

/// <summary>
/// C4 Phase D - credit-limit request and history. One table serves both the
/// approval workflow (Pending) and the history (Approved, Rejected, Expired).
/// The current limit for a customer is the latest Approved row (highest ApprovedAt).
/// Removing credit is done by approving a new row with ApprovedAmount = 0, not by
/// deleting history. See C4 ADR 004 D9, D14.
/// </summary>
public class CreditLimitApproval : TenantAwareEntity
{
    public Guid CustomerId { get; set; }
    public decimal RequestedAmount { get; set; }
    public decimal? ApprovedAmount { get; set; }
    public CreditLimitApprovalState State { get; set; } = CreditLimitApprovalState.Pending;

    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public Guid RequestedByUserId { get; set; }

    public DateTime? ApprovedAt { get; set; }
    public Guid? ApprovedByUserId { get; set; }

    public string? RejectionReason { get; set; }

    /// <summary>
    /// The ApprovalToken (Purpose = CreditLimitChange) that authorized this change.
    /// Null while Pending; set on Approved or Rejected.
    /// </summary>
    public Guid? ApprovalTokenId { get; set; }

    /// <summary>
    /// Pending requests expire after a configured window. NULL for Approved/Rejected
    /// rows (they have no expiry). Used by the pending-expiry sweep. See C4 ADR 004 D9.
    /// </summary>
    public DateTime? ExpiresAt { get; set; }

    public BoutiquePOS.Domain.Entities.Customer.Customer Customer { get; set; } = null!;

    /// <summary>
    /// Navigation to the approval token. Nullable because the token is attached
    /// on approval, not on creation.
    /// </summary>
    public BoutiquePOS.Domain.Entities.Billing.ApprovalToken? ApprovalToken { get; set; }
}