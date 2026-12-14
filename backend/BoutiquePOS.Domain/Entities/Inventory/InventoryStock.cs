using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Catalog;

namespace BoutiquePOS.Domain.Entities.Inventory;

public class InventoryStock : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }
    public decimal QuantityOnHand { get; set; }

    // C4 - moving weighted-average costing.
    public decimal? AverageCost { get; set; }
    public decimal? TotalCostValue { get; set; }

    // C4 Phase C - disposition buckets. QuantityOnHand excludes these.
    public decimal DamagedQuantity { get; set; }
    public decimal QuarantinedQuantity { get; set; }
    public decimal WrittenOffQuantity { get; set; }
    public decimal? DamagedCostValue { get; set; }
    public decimal? QuarantinedCostValue { get; set; }
    public decimal? WrittenOffCostValue { get; set; }

    public DateTime LastUpdatedAt { get; set; } = DateTime.UtcNow;
    public ProductVariant ProductVariant { get; set; } = null!;
}
