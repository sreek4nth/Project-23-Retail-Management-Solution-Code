using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Inventory;

/// <summary>
/// Records a manual stock correction.
/// QuantityChange is negative for reductions (Damage, Loss, Theft)
/// and positive for additions (FoundStock, Correction).
/// Every StockAdjustment produces one InventoryLedger row and mutates InventoryStock.
/// </summary>
public class StockAdjustment : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }

    public AdjustmentType AdjustmentType { get; set; }

    /// <summary>
    /// Signed quantity change. Negative = stock reduced, Positive = stock increased.
    /// Cannot be zero.
    /// </summary>
    public int QuantityChange { get; set; }

    /// <summary>Mandatory explanation for the adjustment.</summary>
    public string Reason { get; set; } = string.Empty;

    public Guid AdjustedByUserId { get; set; }

    public DateTime AdjustedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public ProductVariant ProductVariant { get; set; } = null!;
}
