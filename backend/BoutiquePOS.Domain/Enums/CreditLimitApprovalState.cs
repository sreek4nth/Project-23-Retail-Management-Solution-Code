namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// C4 Phase D - state machine for a credit-limit request.
/// One CreditLimitApproval table serves both the approval workflow (Pending)
/// and the history (Approved, Rejected, Expired).
/// See C4 ADR 004 D9.
/// </summary>
public enum CreditLimitApprovalState
{
    Pending,
    Approved,
    Rejected,
    Expired
}