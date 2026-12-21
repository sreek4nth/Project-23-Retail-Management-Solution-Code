using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Estimates;

// W2 slice 6a: one priced line, saved as the server priced it (snapshots), so converting it
// later (W2-6b) keeps the quoted values even if rates or prices change.
public class EstimateLine : TenantAwareEntity
{
    public Guid EstimateId { get; set; }
    public Estimate Estimate { get; set; } = null!;
    public int LineNumber { get; set; }

    public Guid ProductVariantId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductNameSnapshot { get; set; } = string.Empty;
    public string SkuSnapshot { get; set; } = string.Empty;
    public string? HsnCodeSnapshot { get; set; }

    // Base-unit quantity and price per base unit (as on sale lines).
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }

    // Selling rate used (null = selling price).
    public int? RateSlot { get; set; }
    public string? RateName { get; set; }

    // Unit typed (for example 2 TIN), as on sale lines (null = base unit).
    public string? EnteredUnitCode { get; set; }
    public decimal? EnteredUnitFactor { get; set; }
    public decimal? EnteredQuantity { get; set; }
    public Guid? EnteredUnitId { get; set; }

    public decimal GstRate { get; set; }
    public bool TaxInclusive { get; set; }
    public decimal LineSubtotal { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstAmount { get; set; }
    public decimal LineTotal { get; set; }

    // W2-6b: the invoice this line became (null = not converted).
    public Guid? ConvertedSaleId { get; set; }
    public DateTime? ConvertedAt { get; set; }
}
