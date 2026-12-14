namespace BoutiquePOS.Application.Features.Reports.Tax;

public class TaxHsnReportResponse
{
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }

    // Explicit inclusion rule so the report is self-describing (VAL-REPORT-02/03).
    // C4 final run (B.12): ADR-006 D3 - the report aggregates Sale AND SaleReturn
    // snapshots. Returns are netted by their own business date; a return line
    // without a taxable/GST snapshot, and exchange returns, are not estimated and
    // are counted below instead (same rule as the Margin report).
    public string Basis { get; set; } =
        "Posted sales less sale returns, each by its own business date (configured cutoff), using sale-time and return-time tax snapshots. Exchange returns and return lines without a tax snapshot are not netted (see counts).";

    public int ReturnLineCount { get; set; }
    public int UnknownTaxReturnLineCount { get; set; }
    public int ExcludedExchangeCount { get; set; }

    public List<TaxHsnRow> Rows { get; set; } = new();
    public decimal TotalTaxableAmount { get; set; }
    public decimal TotalGstAmount { get; set; }
    public decimal TotalLineAmount { get; set; }
}

public class TaxHsnRow
{
    // String, never numeric: leading zeros (for example 0910) must survive.
    public string HsnCode { get; set; } = string.Empty;
    public decimal GstRate { get; set; }
    public decimal Quantity { get; set; }
    public int LineCount { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstAmount { get; set; }
    public decimal LineAmount { get; set; }
}