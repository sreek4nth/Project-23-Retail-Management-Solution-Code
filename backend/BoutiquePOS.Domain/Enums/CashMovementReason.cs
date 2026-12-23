namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// C4 Phase E: reason category for a manual cash movement (ADR 005 D8).
/// Reason = Other requires a non-empty ReasonDetail on the CashMovement row.
/// </summary>
public enum CashMovementReason
{
    FloatAdjustment = 0,
    MiscDeposit = 1,
    MiscWithdrawal = 2,
    SupplierPayment = 3,
    PettyExpense = 4,
    Other = 5,
    CommissionPayout = 6   // W5 slice 1: posted only by the painter payout (not chosen by hand)
}