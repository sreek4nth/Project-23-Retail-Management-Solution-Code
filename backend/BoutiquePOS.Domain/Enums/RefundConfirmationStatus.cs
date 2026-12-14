namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// C4 P1-E: whether a recorded RefundTransaction represents money that has
/// actually left the shop (or store credit actually issued), independent of
/// RefundReservation.State (which the reviewer noted conflates "recorded" with
/// "confirmed" for UPI). Cash and StoreCredit are Confirmed the instant they
/// are recorded (cash is counted into hand; store credit issuance is our own
/// atomic ledger write - both are fully within this system's control). UPI
/// starts PendingConfirmation: a reference number alone is not proof the
/// customer actually received the money. A manager later confirms or fails it
/// after independently verifying the external payment. See
/// docs/c4/C4_ADR_002_Refund_Reservation_Model.md (P1-E note).
///
/// This does not change RefundReservation.State's own meaning or timing
/// (Option A, owner decision 23 Nov 2026): the reservation still transitions
/// to Settled when the refund is recorded, for all three modes, exactly as
/// before. Every consumer that reports "money actually out" (RefundedAmount,
/// cash reconciliation, dashboards) must read ConfirmationStatus, not just
/// reservation state or the mere existence of a RefundTransaction.
/// </summary>
public enum RefundConfirmationStatus
{
    Confirmed,
    PendingConfirmation,
    FailedConfirmation
}
