using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Customer;

/// <summary>
/// C4 Phase D - per-customer store-credit header. One row per customer per tenant.
/// This is the lock target for all store-credit writes: SELECT ... FOR UPDATE on this
/// row serializes concurrent Issue and Redeem operations, preventing lost updates.
/// CurrentBalance is a cached value; the authoritative value is
/// SUM(StoreCreditLedger.AmountDelta). A reconciliation invariant (test + Phase E job)
/// asserts the two are equal. See C4 ADR 004 D5.
/// </summary>
public class StoreCreditAccount : TenantAwareEntity
{
    public Guid CustomerId { get; set; }

    /// <summary>
    /// Cached sum of StoreCreditLedger.AmountDelta for this customer.
    /// Updated in the same transaction as every ledger insert. Never edited directly.
    /// </summary>
    public decimal CurrentBalance { get; set; }

    /// <summary>
    /// Optimistic-read guard. Incremented on every write. Read paths that do not
    /// need the FOR UPDATE lock can use this to detect concurrent modification.
    /// </summary>
    public long RowVersion { get; set; }

    public BoutiquePOS.Domain.Entities.Customer.Customer Customer { get; set; } = null!;
}