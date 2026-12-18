using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Catalog;

namespace BoutiquePOS.Domain.Entities.Inventory;

/// <summary>
/// Records a single stock receipt event (purchase, opening stock, transfer-in).
/// Every StockEntry produces one InventoryLedger row and increments InventoryStock.
///
/// Phase 8 addition: optional SupplierId links the entry to a supplier master record
/// for purchase history reporting. Does not introduce purchase order workflow.
/// </summary>
public class StockEntry : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }

    /// <summary>Quantity received. Must be greater than zero.</summary>
    public int Quantity { get; set; }

    /// <summary>Cost price per unit at the time of this entry.</summary>
    public decimal CostPrice { get; set; }

    /// <summary>Optional purchase order or GRN reference number.</summary>
    public string? ReferenceNumber { get; set; }

    public DateOnly EntryDate { get; set; }

    public string? Notes { get; set; }

    public Guid CreatedByUserId { get; set; }

    // Phase 8 — optional supplier linkage (no PO workflow; read-model only)
    public Guid? SupplierId { get; set; }

    // W1 slice 6c (NR-05): the unit the user typed the quantity in, saved as it was then.
    // Null when no unit was chosen. The quantity above is always in the item's base unit.
    public string? EnteredUnitCode { get; set; }
    public decimal? EnteredUnitFactor { get; set; }
    public decimal? EnteredQuantity { get; set; }

    // Navigation
    public ProductVariant ProductVariant { get; set; } = null!;
    public Supplier.Supplier? Supplier { get; set; }
}