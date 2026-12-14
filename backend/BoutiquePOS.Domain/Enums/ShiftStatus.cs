namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// C4 Phase E: lifecycle state of a cashier shift (ADR 005 D1, D7).
/// Open -> Closed -> (Reopen -> Open) -> Closed ...; each close is a
/// versioned ShiftClose row, never an edit of a prior close.
/// </summary>
public enum ShiftStatus
{
    Open = 0,
    Closed = 1
}