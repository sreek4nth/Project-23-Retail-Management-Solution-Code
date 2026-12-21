using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Shifts;

/// <summary>
/// C4 Phase E: a cashier shift (ADR 005 D1, D2, D6, D7).
///
/// Identity and scope:
///   TenantId, StoreId, CashierUserId - the shift's owning tuple. At most one
///   open shift per (TenantId, StoreId, CashierUserId) is enforced by a partial
///   unique index in the migration.
///
/// Lifecycle:
///   OpenedAt, OpenedByUserId - set at OpenShift. BusinessDate is stamped at
///   open (D2) and never rewritten - a cutoff-spanning shift keeps the
///   BusinessDate of its open.
///   Status - Open or Closed (ShiftStatus enum).
///   ClosedAt, ClosedByUserId - set at CloseShift. Cleared by ReopenShift (D7);
///   the corresponding ShiftClose row is preserved, not deleted.
///
/// Cash:
///   OpeningFloat - the cash the cashier counts in at open. Non-negative.
///   CurrentCloseId - pointer to the latest ShiftClose row. Null while open
///   and before the first close; advances to the newly created close after
///   each close (including re-close after reopen).
///
/// Reopen trail (D7):
///   ReopenedAt, ReopenedByUserId, ReopenReason, ReopenApprovalTokenId - set
///   by ReopenShift; each reopen overwrites these (a shift that is reopened,
///   re-closed, and reopened again records only the most recent reopen's
///   reason and token). Per-reopen history for audit is available from
///   AuditLogs and ApprovalTokens; the Shift row intentionally carries only
///   the most recent reopen fact, matching the ADR 005 D7 text.
/// </summary>
public class Shift : TenantAwareEntity
{
    public Guid StoreId { get; set; }

    // W2 slice 2a (GAP-W1-021): the W1 shop and counter this shift is opened at.
    // Required once the group has shops; null on shifts opened before that.
    // Every sale, return and refund taken in the shift is recorded for this shop.
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }

    public Guid CashierUserId { get; set; }
    public Guid OpenedByUserId { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateOnly BusinessDate { get; set; }
    public decimal OpeningFloat { get; set; }

    public ShiftStatus Status { get; set; } = ShiftStatus.Open;

    public DateTime? ClosedAt { get; set; }
    public Guid? ClosedByUserId { get; set; }

    public Guid? CurrentCloseId { get; set; }

    public DateTime? ReopenedAt { get; set; }
    public Guid? ReopenedByUserId { get; set; }
    public string? ReopenReason { get; set; }
    public Guid? ReopenApprovalTokenId { get; set; }
}