namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// C4 Phase B - lifecycle state of a refund reservation. See C4 ADR 002.
/// Terminal states (Settled, Failed, Cancelled) are immutable; corrections
/// create new reservation lines rather than reopening a terminal row.
/// Unknown is terminal-until-resolved: it is set by the stale-reservation
/// sweep and cleared only by ResolveUnknownRefund_Handler.
/// </summary>
public enum RefundReservationState
{
    Pending,
    Settled,
    Failed,
    Unknown,
    Cancelled
}
