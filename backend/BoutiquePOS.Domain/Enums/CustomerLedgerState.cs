namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// C4 Phase D - lifecycle state of a customer ledger row.
/// Posted rows are committed with the credit sale and are authoritative.
/// AuthorizedPending rows are visible to the exposure query but not yet final;
/// they exist only inside an in-flight credit-sale transaction.
/// See C4 ADR 004 D2.
/// </summary>
public enum CustomerLedgerState
{
    Posted,
    AuthorizedPending
}