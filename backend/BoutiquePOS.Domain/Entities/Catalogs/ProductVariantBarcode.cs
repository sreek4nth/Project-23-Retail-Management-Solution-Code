using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Catalog;

/// <summary>
/// Optional barcode alias for a ProductVariant. A variant may have zero or more barcodes.
/// Barcode is stored as string to preserve leading zeroes and avoid numeric coercion.
/// Scoped uniqueness (TenantId, Barcode) is enforced in BoutiqueDbContext.OnModelCreating.
/// </summary>
public class ProductVariantBarcode : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }

    /// <summary>The barcode value as scanned/printed. Stored as string.</summary>
    public string Barcode { get; set; } = string.Empty;

    /// <summary>Free-text note about this alias (e.g. "primary", "old print"). Optional.</summary>
    public string? Note { get; set; }

    /// <summary>
    /// W7-4 (GAP-W7-003): the unit this barcode sells in, for example the BOX barcode of a pack of 12 PCS.
    /// Null = the item's base unit (every barcode before W7-4). Must be one of the variant's units.
    /// </summary>
    public Guid? UnitOfMeasureId { get; set; }

    public ProductVariant ProductVariant { get; set; } = null!;
    public UnitOfMeasure? UnitOfMeasure { get; set; }
}
