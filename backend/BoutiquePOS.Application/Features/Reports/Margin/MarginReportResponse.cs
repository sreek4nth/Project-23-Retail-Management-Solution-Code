namespace BoutiquePOS.Application.Features.Reports.Margin;

public class MarginReportResponse
{
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }

    // Null when a return has an unknown taxable snapshot.
    public decimal? NetTaxableRevenue { get; set; }

    public decimal KnownCostTaxableRevenue { get; set; }
    public decimal KnownCostOfGoodsSold { get; set; }
    public decimal KnownCostMargin { get; set; }

    // Null when unknown costs, unknown return values or exchanges prevent a complete total.
    public decimal? TotalMargin { get; set; }

    public int UnknownCostLineCount { get; set; }
    public int UnknownTaxableReturnLineCount { get; set; }
    public int ExcludedExchangeCount { get; set; }

    public string Basis { get; set; } =
        "Tax-exclusive sale and return snapshots, attributed by business date. " +
        "Cost uses original sale-time snapshots. Unknown values are not estimated.";

    public string ExchangeNote { get; set; } =
        "Exchanges are excluded because the current exchange workflow does not " +
        "persist the required return and replacement financial snapshots.";
}
