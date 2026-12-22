namespace BoutiquePOS.Application.Features.Reports.CustomerBalances;

public class CustomerBalancesReportResponse
{
    public DateTime AsOfUtc { get; set; }

    public string Basis { get; set; } =
        "Balance = SUM(AmountDelta) of Posted customer ledger rows. AuthorizedPending is shown separately and never added to the posted balance. Ageing applies collections to the oldest charges first (FIFO), by posting date; this is a reporting convention, not an accounting standard.";

    public List<CustomerBalanceRow> Rows { get; set; } = new();
    public decimal TotalPostedBalance { get; set; }
    public decimal TotalPendingAuthorized { get; set; }
    /// <summary>W4 slice 1: the entity the report is for (null = consolidated).</summary>
    public Guid? LegalEntityId { get; set; }
    /// <summary>W4 slice 1: posted balance per legal entity; their sum equals the consolidated total.</summary>
    public List<EntityTotal> Entities { get; set; } = new();
}
/// <summary>W4 slice 1: one legal entity's total in this report (null entity = group without shops).</summary>
public class EntityTotal
{
    public Guid? LegalEntityId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Total { get; set; }
}


public class CustomerBalanceRow
{
    public Guid CustomerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public decimal PostedBalance { get; set; }
    public decimal PendingAuthorized { get; set; }
    public decimal? ApprovedLimit { get; set; }
    public bool OverLimit { get; set; }
    public decimal Age0To30 { get; set; }
    public decimal Age31To60 { get; set; }
    public decimal Age61To90 { get; set; }
    public decimal Age90Plus { get; set; }
    public decimal UnagedBalance { get; set; }
}