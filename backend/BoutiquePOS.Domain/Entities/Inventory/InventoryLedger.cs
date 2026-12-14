using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Enums;
namespace BoutiquePOS.Domain.Entities.Inventory;
public class InventoryLedger : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }
    public MovementType MovementType { get; set; }
    public Guid ReferenceId { get; set; }
    public decimal QuantityBefore { get; set; }
    public decimal QuantityChange { get; set; }
    public decimal QuantityAfter { get; set; }

    // C4 - cost basis for this movement (see docs/c4/C4_ADR_001_Costing_Model.md).
    // UnitCost = weighted-average at time of movement. CostDelta = signed total
    // cost (+inward, -outward). NULL for historical movements.
    public decimal? UnitCost { get; set; }
    public decimal? CostDelta { get; set; }

    public string Reason { get; set; } = string.Empty;
    public Guid CreatedByUserId { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public ProductVariant ProductVariant { get; set; } = null!;
}
