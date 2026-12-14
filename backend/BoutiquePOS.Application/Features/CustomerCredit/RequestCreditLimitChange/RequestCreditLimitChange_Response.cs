namespace BoutiquePOS.Application.Features.CustomerCredit.RequestCreditLimitChange;

public class RequestCreditLimitChange_Response
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public decimal RequestedAmount { get; set; }
    public string State { get; set; } = string.Empty;
    public DateTime RequestedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}