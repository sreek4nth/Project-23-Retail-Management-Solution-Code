using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Inventory;

/// <summary>
/// C4 - Per-event cost layer for a product variant. Source of truth for
/// moving weighted-average costing. One row per cost-bearing receipt event
/// (opening balance, goods receipt, purchase return reversal, positive
/// adjustment). Outward movements consume the denormalized
/// InventoryStock.AverageCost but do not modify layers; layers are retained
/// for audit and future FIFO/LIFO migration. See C4 ADR 001.
/// </summary>
public class StockCostLayer : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }
    public decimal RemainingQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
    public CostLayerReferenceType ReferenceType { get; set; }
    public Guid ReferenceId { get; set; }
    public bool IsEstimated { get; set; }
    public string? EstimatedReason { get; set; }

    // Navigation
    public ProductVariant ProductVariant { get; set; } = null!;
}
