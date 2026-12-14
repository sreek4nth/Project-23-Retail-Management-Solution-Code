namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// C4 ADR 002 addendum (2026-12-04, A03) - tags which of the (at most two)
/// RefundReservation rows ProcessExchange creates against one SaleReturnItemId
/// a given row represents. NULL on every ordinary (non-exchange, or unsplit
/// exchange) reservation. See RefundReservation.AllocationKind.
/// </summary>
public enum RefundReservationAllocationKind
{
    /// <summary>This row's ReservedAmount is applied as credit toward the replacement sale.</summary>
    ExchangeCredit,

    /// <summary>This row's ReservedAmount is an actual refund paid back to the customer.</summary>
    Refund
}
