namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// C4 Phase E: structural direction of a manual cash movement (ADR 005 D8).
/// PaidIn adds cash to the drawer; PaidOut removes cash. Sale/refund/
/// collection/supplier-payment cash is derived from ledgers at
/// reconciliation and is NOT a CashMovement row.
/// </summary>
public enum CashMovementType
{
    PaidIn = 0,
    PaidOut = 1
}