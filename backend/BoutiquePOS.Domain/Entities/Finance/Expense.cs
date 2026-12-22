using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Finance;

/// <summary>
/// W4 slice 4 (NR-18; check W4-03): an expense paid by a shop.
///
/// The category is a plain label typed by the user (for example "Tea", "Courier"). It is NOT mapped to any
/// account: how expenses are classified and posted is a customer decision (DEC-07) and nothing here posts to
/// a ledger. A cash expense is paid out of the recorder's open shift and is also written as a cash movement
/// (PaidOut, PettyExpense) so the drawer count stays on one source of truth; CashMovementId links the two.
/// A non-cash expense (UPI or card) does not touch the drawer. The business date is the day it was recorded
/// (never back-dated), the same rule as every other posting.
/// </summary>
public class Expense : TenantAwareEntity
{
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public Guid? ShiftId { get; set; }
    public Guid? CashMovementId { get; set; }

    public DateOnly BusinessDate { get; set; }
    public DateTime OccurredAt { get; set; }

    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? Reference { get; set; }

    public Guid RecordedByUserId { get; set; }
}
