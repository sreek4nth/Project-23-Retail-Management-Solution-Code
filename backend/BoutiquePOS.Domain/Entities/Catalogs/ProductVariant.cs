using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Inventory;

namespace BoutiquePOS.Domain.Entities.Catalog;

public class ProductVariant : TenantAwareEntity
{
    public Guid ProductId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal CostPrice { get; set; }
    public decimal SellingPrice { get; set; }
    // C3: Maximum Retail Price - price printed on the tag. Nullable (DEC-15).
    public decimal? Mrp { get; set; }
    public bool IsActive { get; set; } = true;

    // Navigation â€” Phase 1
    public Product Product { get; set; } = null!;

    // Navigation â€” Phase 2 (CLR only, no schema change)
    public InventoryStock? InventoryStock { get; set; }
    public ICollection<StockEntry> StockEntries { get; set; } = new List<StockEntry>();
    public ICollection<StockAdjustment> StockAdjustments { get; set; } = new List<StockAdjustment>();
    public ICollection<InventoryLedger> InventoryLedger { get; set; } = new List<InventoryLedger>();
    public LowStockConfiguration? LowStockConfiguration { get; set; }
    // C3: barcode aliases
    public ICollection<ProductVariantBarcode> Barcodes { get; set; } = new List<ProductVariantBarcode>();

}
