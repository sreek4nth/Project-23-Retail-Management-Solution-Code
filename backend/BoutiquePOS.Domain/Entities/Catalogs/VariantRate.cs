using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Catalog;

// W1 slice 7a (NR-06): up to five selling rates per item (variant), in slots 1 to 5.
// The slot names are company settings (catalog.rate_name_1..5); real names and which rate is used
// first are customer decision DEC-03. A slot without a row has no rate. SellingPrice is not changed.
public class VariantRate : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }
    public int Slot { get; set; }
    public decimal Price { get; set; }

    public ProductVariant ProductVariant { get; set; } = null!;
}

// W1 slice 7a (NR-07): every change of a rate, kept for history. Never changed or deleted.
public class VariantRateChange : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }
    public int Slot { get; set; }
    public decimal? OldPrice { get; set; } // null = there was no rate
    public decimal? NewPrice { get; set; } // null = the rate was removed
    public Guid ChangedByUserId { get; set; }
    public DateTime ChangedAt { get; set; }
}
