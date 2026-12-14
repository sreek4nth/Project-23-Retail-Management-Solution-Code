using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Catalog;

namespace BoutiquePOS.Domain.Entities.Tax;

public class ProductTaxMapping : TenantAwareEntity
{
    public Guid           ProductVariantId { get; set; }
    public ProductVariant ProductVariant   { get; set; } = null!;
    public Guid           HsnCodeId        { get; set; }
    public HsnCode        HsnCode          { get; set; } = null!;
    public DateTime       EffectiveFrom    { get; set; } = DateTime.UtcNow;
    public Guid           CreatedByUserId  { get; set; }
}