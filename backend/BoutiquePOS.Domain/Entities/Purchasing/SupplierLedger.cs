using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Purchasing;

public class SupplierLedger : TenantAwareEntity
{
    public Guid SupplierId { get; set; }

    // W4 slice 1 (NR-16, NR-17; W4-01/W4-02): the shop and legal entity whose books this row belongs to.
    // Set on posting (see FinanceBooks); null only for a group that has no shops (single-store C4 behaviour).
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public SupplierLedgerMovementType MovementType { get; set; }
    public Guid ReferenceId { get; set; }
    public decimal AmountDelta { get; set; }
    public decimal BalanceAfter { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid CreatedByUserId { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    public Supplier.Supplier Supplier { get; set; } = null!;
}
