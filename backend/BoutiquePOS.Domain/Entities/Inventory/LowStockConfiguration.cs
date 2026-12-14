using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Catalog;

namespace BoutiquePOS.Domain.Entities.Inventory;

/// <summary>
/// Stores the minimum stock threshold for a product variant within a tenant.
/// One row per (TenantId, ProductVariantId). Upserted, never duplicated.
/// A variant is flagged as low-stock when InventoryStock.QuantityOnHand &lt;= ThresholdQuantity.
/// </summary>
public class LowStockConfiguration : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }

    /// <summary>Minimum acceptable quantity. Must be at least 1.</summary>
    public int ThresholdQuantity { get; set; }

    // Navigation
    public ProductVariant ProductVariant { get; set; } = null!;
}
