using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Purchasing;

public class SupplierLedger : TenantAwareEntity
{
    public Guid SupplierId { get; set; }
    public SupplierLedgerMovementType MovementType { get; set; }
    public Guid ReferenceId { get; set; }
    public decimal AmountDelta { get; set; }
    public decimal BalanceAfter { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid CreatedByUserId { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    public Supplier.Supplier Supplier { get; set; } = null!;
}
