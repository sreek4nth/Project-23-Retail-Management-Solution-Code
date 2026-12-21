using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Billing;

public class SaleItem : TenantAwareEntity
{
    public Guid SaleId { get; set; }
    public Guid ProductVariantId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }

    // C4 P0-5 (DEC-06 #2): manual selling-price override. When the cashier sold
    // the line at a manager-approved price, UnitPrice is that price and this holds
    // the catalogue SellingPrice at the time of sale. Null when no override.
    // W1 slice 7c: when a selling rate was chosen, it holds that rate's price instead.
    public decimal? ListUnitPriceSnapshot { get; set; }

    // W1 slice 7c (NR-06): the selling rate used for this line, as it was then (null = selling price).
    public int? RateSlotSnapshot { get; set; }
    public string? RateNameSnapshot { get; set; }
    public DiscountType? LineDiscountType { get; set; }
    public decimal? LineDiscountValue { get; set; }
    public decimal LineDiscountAmount { get; set; }
    public decimal GstRate { get; set; }
    public bool TaxInclusiveSnapshot { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstAmount { get; set; }

    // C4 - cost basis captured at sale time (see docs/c4/C4_ADR_001_Costing_Model.md).
    // NULL for sales posted before the C4 costing migration; margin reports must
    // label these rows as "cost basis unknown."
    public decimal? UnitCostSnapshot { get; set; }

    public decimal LineTotal { get; set; }
    public string? ProductNameSnapshot { get; set; }
    public string? ProductCodeSnapshot { get; set; }
    public string? SkuSnapshot { get; set; }
    public string? HsnCodeSnapshot { get; set; }
    public string? SizeSnapshot { get; set; }
    public string? ColorSnapshot { get; set; }

    // W2 slice 4a (GAP-W1-026): when the line was sold in one of the item's units (for example
    // 2 TIN), the unit code, its factor (base units in 1 of the unit) and the typed quantity, as
    // they were at the sale. Quantity, prices and stock stay in the base unit. Null = base unit.
    public string? EnteredUnitCode { get; set; }
    public decimal? EnteredUnitFactor { get; set; }
    public decimal? EnteredQuantity { get; set; }

    public Sale Sale { get; set; } = null!;
    public ProductVariant ProductVariant { get; set; } = null!;
}
