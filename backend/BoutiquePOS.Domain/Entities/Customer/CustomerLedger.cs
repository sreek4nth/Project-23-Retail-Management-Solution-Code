using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Customer;

/// <summary>
/// C4 Phase D - append-only customer receivable ledger.
/// Positive AmountDelta means the customer owes the shop more (credit sale posted).
/// Negative AmountDelta means the customer paid (collection, reversal of a credit sale).
/// BalanceAfter is a per-row snapshot mirroring SupplierLedger; the authoritative
/// balance is always SUM(AmountDelta). Never edit or delete a row; corrections are
/// compensating rows. See C4 ADR 004 D1, D2, D8.
/// </summary>
public class CustomerLedger : TenantAwareEntity
{
    public Guid CustomerId { get; set; }

    // W4 slice 1 (NR-16, NR-17; W4-01/W4-02): the shop and legal entity whose books this row belongs to.
    // Set on posting (see FinanceBooks); null only for a group that has no shops (single-store C4 behaviour).
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public CustomerLedgerState State { get; set; } = CustomerLedgerState.Posted;
    public decimal AmountDelta { get; set; }
    public decimal BalanceAfter { get; set; }
    public string ReferenceType { get; set; } = string.Empty;
    public Guid? ReferenceId { get; set; }
    public DateTime PostedAt { get; set; } = DateTime.UtcNow;
    public Guid CreatedByUserId { get; set; }
    public string? Notes { get; set; }

    public BoutiquePOS.Domain.Entities.Customer.Customer Customer { get; set; } = null!;
}