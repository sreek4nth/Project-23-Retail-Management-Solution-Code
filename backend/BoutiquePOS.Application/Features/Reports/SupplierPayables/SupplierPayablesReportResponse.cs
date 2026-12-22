namespace BoutiquePOS.Application.Features.Reports.SupplierPayables;

public class SupplierPayablesReportResponse
{
    public DateTime AsOfUtc { get; set; }

    public string Basis { get; set; } =
        "Payable = SUM(AmountDelta) of supplier ledger rows (bills positive; payments, purchase-return credits negative). Unbilled receipts are goods received but not yet matched to a posted bill and not sent back by a posted purchase return; they are shown separately and are NOT part of the payable. Ageing applies credits to the oldest charges first (FIFO), a reporting convention.";

    public List<SupplierPayableRow> Rows { get; set; } = new();
    public decimal TotalPayable { get; set; }
    public decimal TotalUnbilledReceiptValue { get; set; }
    /// <summary>W4 slice 1: the entity the report is for (null = consolidated). Unbilled receipts are not split by entity.</summary>
    public Guid? LegalEntityId { get; set; }
    /// <summary>W4 slice 1: payable per legal entity; their sum equals the consolidated payable.</summary>
    public List<BoutiquePOS.Application.Features.Reports.CustomerBalances.EntityTotal> Entities { get; set; } = new();
}

public class SupplierPayableRow
{
    public Guid SupplierId { get; set; }
    public string SupplierCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal PayableBalance { get; set; }
    public decimal UnbilledReceiptValue { get; set; }
    public decimal Age0To30 { get; set; }
    public decimal Age31To60 { get; set; }
    public decimal Age61To90 { get; set; }
    public decimal Age90Plus { get; set; }
}