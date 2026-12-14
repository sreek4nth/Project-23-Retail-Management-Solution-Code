using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Returns;

/// <summary>
/// C4 Phase B - locks a refundable entitlement on a single SaleReturnItem line
/// while the refund is being processed. One row per SaleReturnItem line for
/// ProcessReturn/SettleRefund; whole-line and immutable ReservedAmount there
/// (partial refunds are modeled as multiple SaleReturnItem lines, not partial
/// reservations). ProcessExchange only (C4 ADR 002 addendum, 2026-12-04, A03)
/// may create exactly two rows against one SaleReturnItemId, both written
/// directly as Settled in the same atomic transaction - see AllocationKind.
/// Double-refund races are prevented at the database level by the partial
/// unique index on (SaleReturnItemId) WHERE State IN ('Pending','Unknown'),
/// backed by SELECT ... FOR UPDATE on the original SaleItem in
/// ProcessReturn_Handler. The index does not restrict Settled rows, so the
/// ProcessExchange exception needs no schema change. See C4 ADR 002.
/// </summary>
public class RefundReservation : TenantAwareEntity
{
    public Guid SaleReturnItemId { get; set; }

    /// <summary>
    /// C4 ADR 002 addendum (2026-12-04, A03): set only by ProcessExchange when
    /// a return line's value is divided into two Settled reservations against
    /// the same SaleReturnItemId - ExchangeCredit for the portion applied to
    /// the replacement sale, Refund for the portion actually paid back to the
    /// customer. NULL for every ordinary ProcessReturn/SettleRefund reservation
    /// and for any single, unsplit ProcessExchange reservation.
    /// </summary>
    public RefundReservationAllocationKind? AllocationKind { get; set; }
    public decimal ReservedQuantity { get; set; }
    public decimal ReservedAmount { get; set; }
    public RefundReservationState State { get; set; } = RefundReservationState.Pending;
    public DateTime ReservedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Non-null iff State is terminal (Settled, Failed, Cancelled).
    /// Stays NULL for Unknown - Unknown is unresolved, not resolved.
    /// </summary>
    public DateTime? ResolvedAt { get; set; }

    /// <summary>
    /// Captured on every Unknown -> Settled/Failed transition. Forward-compat
    /// for a Phase D+ permission gate; no schema change will be needed then.
    /// </summary>
    public Guid? ResolvedByUserId { get; set; }

    /// <summary>Set on Unknown -> Settled/Failed and on Pending -> Cancelled.</summary>
    public string? ResolutionReason { get; set; }

    /// <summary>
    /// C4 P0-C correction: timestamp of the most recent in-progress settlement
    /// attempt on this (still-Pending) reservation, written via
    /// IRefundReservationAttemptTracker on an independent connection/commit
    /// BEFORE the real settlement transaction begins - so it survives even if
    /// that transaction never commits (process crash, connection loss).
    /// Cleared back to NULL whenever an attempt concludes cleanly (success -
    /// the reservation is terminal anyway; or a definitive, synchronous
    /// failure - nothing happened, there is no uncertainty to flag).
    ///
    /// RefundReservationSweeper only transitions Pending -> Unknown when this
    /// is non-null and older than the stale threshold: a reservation nobody
    /// has ever tried to settle, or whose last attempt resolved cleanly, stays
    /// Pending indefinitely, no matter how old ReservedAt is. Only a
    /// reservation with a genuinely dangling attempt - one that started and
    /// never cleanly finished - is flagged Unknown. See ADR 002 Section 6 and
    /// the C4 review correction to DEC-06 (23 Nov 2026): "Unknown" must mean
    /// genuine uncertainty about a settlement attempt, not merely that a
    /// return has sat idle.
    /// </summary>
    public DateTime? SettlementAttemptedAt { get; set; }

    // Navigation
    public SaleReturnItem SaleReturnItem { get; set; } = null!;
}
