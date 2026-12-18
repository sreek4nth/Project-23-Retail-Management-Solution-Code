using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Catalog;

// W1 slice 6b (NR-05): the units of one item (variant).
// One row is the base unit (IsBase, Factor 1): stock is counted in it. The other rows are extra units:
// 1 of the extra unit = Factor base units (for example 1 BOX = 12 PCS).
// Kept in its own table so existing variant rows and code do not change.
public class ProductVariantUnit : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }
    public Guid UnitOfMeasureId { get; set; }

    /// <summary>Base units in one of this unit. Always 1 for the base unit.</summary>
    public decimal Factor { get; set; } = 1m;

    public bool IsBase { get; set; }

    public ProductVariant ProductVariant { get; set; } = null!;
    public UnitOfMeasure UnitOfMeasure { get; set; } = null!;
}
