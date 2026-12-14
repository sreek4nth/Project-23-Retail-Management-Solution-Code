using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Shifts;

/// <summary>
/// C4 Phase E: a manual cash movement in a shift (ADR 005 D8).
///
/// Manual movements only: opening-float is on Shift.OpeningFloat; PaidIn and
/// PaidOut are rows here. Sale cash, refund cash, collection cash, and supplier
/// payment cash are DERIVED at reconciliation time from PaymentSplit,
/// RefundTransaction, CustomerCollection, and SupplierPayment respectively -
/// they are not CashMovement rows, to avoid a second source of truth.
///
/// Fields:
///   Type - PaidIn or PaidOut (CashMovementType). Structural, not a sign.
///   Reason - category (CashMovementReason). Reason = Other requires a
///   non-empty ReasonDetail (enforced in handler + validator + check
///   constraint).
///   Amount - non-negative. Direction is carried by Type.
///   BusinessDate - stamped at insert per ADR 005 D2; derived from OccurredAt
///   via BusinessDayResolver, never backdated.
///   RecordedByUserId - the cashier who entered the movement.
/// </summary>
public class CashMovement : TenantAwareEntity
{
    public Guid ShiftId { get; set; }
    public CashMovementType Type { get; set; }
    public CashMovementReason Reason { get; set; }
    public decimal Amount { get; set; }
    public string? ReasonDetail { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateTime OccurredAt { get; set; }
    public Guid RecordedByUserId { get; set; }
}