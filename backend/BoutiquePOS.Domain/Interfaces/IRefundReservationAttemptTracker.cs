namespace BoutiquePOS.Domain.Interfaces;

/// <summary>
/// C4 P0-C correction: marks/clears RefundReservation.SettlementAttemptedAt on a
/// connection and transaction that is INDEPENDENT of the caller's own ambient
/// transaction (if any), so the mark survives even when the caller's own
/// transaction later rolls back or the process crashes before it commits.
///
/// This is the only reason this interface exists: SettleRefund_Handler (and
/// SettleReturnRefunds_Handler, which wraps it in its own outer transaction)
/// must be able to say "I am about to attempt this settlement" in a way that
/// is durable *before* doing the risky work, and "that attempt concluded
/// cleanly" in a way that is durable immediately *after* - regardless of
/// whether the risky work's own transaction ever commits. A write on the same
/// DbContext/connection as the ambient transaction would not give this
/// guarantee: it would commit or roll back together with everything else,
/// which defeats the purpose (see C4 ADR 002 Section 6, P0-C correction note).
///
/// Implementations must open and fully commit (or fail outright) their own
/// physical connection per call - never participate in a transaction supplied
/// by the caller.
/// </summary>
public interface IRefundReservationAttemptTracker
{
    /// <summary>
    /// Durably records that a settlement attempt is starting now. Call this
    /// immediately before beginning the real (ExecuteUpdateAsync Pending ->
    /// Settled, RecordRefund, etc.) work, after all read-only validation has
    /// already passed.
    /// </summary>
    /// <returns>True only when this call successfully claims the Pending reservation.</returns>
    Task<bool> MarkAttemptStartedAsync(Guid reservationId, DateTime attemptedAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Durably clears the attempt marker. Call this whenever a settlement
    /// attempt concludes with a definitive, synchronous outcome - whether
    /// that outcome is success (the reservation is now terminal, so the
    /// sweep will never look at it again, but clearing is still good
    /// hygiene) or a clean failure (nothing was persisted; the reservation
    /// is exactly as it was, so there is no uncertainty to flag). Do NOT
    /// call this if the caller is about to crash/throw unexpectedly - the
    /// whole point is that an uncleared marker is what lets the sweep
    /// distinguish "something went wrong mid-attempt" from "untouched" or
    /// "cleanly resolved".
    /// </summary>
    /// <param name="attemptedAt">The exact timestamp supplied by the attempt that owns this marker.</param>
    Task ClearAttemptAsync(Guid reservationId, DateTime attemptedAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// C4 P0-C recovery correction (24 Nov 2026): durably flips every Pending
    /// reservation whose SettlementAttemptedAt is older than
    /// <paramref name="staleThreshold"/> to Unknown, on a connection independent
    /// of any caller's ambient transaction - exactly like MarkAttemptStartedAsync
    /// and ClearAttemptAsync above, and for the same reason.
    ///
    /// Before this correction, RefundReservationSweeper.SweepAsync ran this same
    /// UPDATE through the caller's own DbContext/transaction. That meant a stale
    /// reservation's Pending -> Unknown transition was only as durable as
    /// whatever else happened later in that same handler call: an unrelated,
    /// perfectly ordinary failure return elsewhere in the handler (which never
    /// reaches CommitAsync) silently rolled the sweep's transition back too,
    /// for every row it touched - not just the one the handler cared about.
    /// Moving the sweep itself onto an independent, immediately-committed
    /// connection removes that dependency entirely: the stale -> Unknown
    /// transition for any given row now commits the instant this call runs,
    /// regardless of what the calling handler does afterward, and regardless
    /// of whether that handler owns its own transaction or is nested inside
    /// a caller's (e.g. SettleRefund_Handler invoked from
    /// SettleReturnRefunds_Handler).
    ///
    /// Scoped to <paramref name="tenantId"/> - this bypasses EF's own
    /// global, fail-closed per-tenant query filter (every TenantAwareEntity,
    /// RefundReservation included), so the raw SQL must enforce tenant
    /// isolation itself instead of relying on that filter.
    /// </summary>
    /// <returns>The number of reservations transitioned.</returns>
    Task<int> SweepStaleAttemptsAsync(Guid tenantId, TimeSpan staleThreshold, CancellationToken cancellationToken = default);
}
