using BoutiquePOS.Domain.Interfaces;

namespace BoutiquePOS.Application.Features.Returns.Common;

/// <summary>
/// C4 Phase B - lazy sweep for stale refund reservations. See ADR 002 section 6.
/// Called at the start of any reservation-touching handler. No scheduler.
///
/// C4 P0-C correction (23 Nov 2026 review): the original DEC-06 reading - any
/// Pending reservation older than 60s becomes Unknown - flagged perfectly
/// ordinary returns a cashier simply hadn't gotten to yet, which is not an
/// uncertain financial transfer and should not require manager investigation.
/// "Unknown" must mean a settlement was actually attempted and its outcome is
/// genuinely uncertain (e.g. the process crashed mid-settlement), not merely
/// that the return has sat idle. The sweep now only acts on reservations that
/// carry a non-null SettlementAttemptedAt older than the threshold -
/// IRefundReservationAttemptTracker is the only thing that sets or clears that
/// column, on an independent connection, around the real settlement attempt in
/// SettleRefund_Handler. A reservation nobody has tried to settle, or whose
/// last attempt resolved cleanly (success or a definitive synchronous
/// failure), stays Pending indefinitely no matter how old ReservedAt is - that
/// is unchanged from the original ADR's acceptance of unbounded idle Pending
/// rows, just now also covering "attempted and cleanly failed".
///
/// Does NOT set ResolvedAt - Unknown is unresolved, not resolved.
///
/// C4 P0-C recovery correction (24 Nov 2026): this used to run the UPDATE
/// directly on the caller's own DbContext/transaction, which meant the
/// Pending -> Unknown transition for a stale row was only as durable as
/// whatever the calling handler did afterward - an unrelated failure return
/// elsewhere in that same handler call (never reaching CommitAsync) silently
/// rolled the sweep's own work back too. The sweep now delegates to
/// IRefundReservationAttemptTracker, which runs it on its own independent,
/// immediately-committed connection - the same durability guarantee
/// MarkAttemptStartedAsync/ClearAttemptAsync already had. See
/// IRefundReservationAttemptTracker.SweepStaleAttemptsAsync.
/// </summary>
public static class RefundReservationSweeper
{
    public const int StaleThresholdSeconds = 60;

    public static Task<int> SweepAsync(
        IRefundReservationAttemptTracker attemptTracker,
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        return attemptTracker.SweepStaleAttemptsAsync(
            tenantId, TimeSpan.FromSeconds(StaleThresholdSeconds), cancellationToken);
    }
}
