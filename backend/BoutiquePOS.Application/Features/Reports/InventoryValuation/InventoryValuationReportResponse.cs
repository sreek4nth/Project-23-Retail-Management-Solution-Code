namespace BoutiquePOS.Application.Features.Reports.InventoryValuation;

public class InventoryValuationReportResponse
{
    public DateTime AsOfUtc { get; set; }

    public string Basis { get; set; } =
        "Moving weighted-average cost (C4 ADR 001). Sellable, damaged and quarantined values are separate. Written-off stock is listed but is not part of inventory value. Rows with unknown cost are counted and excluded from value totals; unknown is never treated as zero.";

    public List<InventoryValuationRow> Rows { get; set; } = new();
    public decimal TotalSellableValue { get; set; }
    public decimal TotalDamagedValue { get; set; }
    public decimal TotalQuarantinedValue { get; set; }
    public decimal TotalWrittenOffValue { get; set; }
    public int UnknownCostRowCount { get; set; }
}

public class InventoryValuationRow
{
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public decimal SellableQuantity { get; set; }
    public decimal? AverageCost { get; set; }
    public decimal? SellableValue { get; set; }
    public decimal DamagedQuantity { get; set; }
    public decimal? DamagedValue { get; set; }
    public decimal QuarantinedQuantity { get; set; }
    public decimal? QuarantinedValue { get; set; }
    public decimal WrittenOffQuantity { get; set; }
    public decimal? WrittenOffValue { get; set; }
    public bool CostKnown { get; set; }
}