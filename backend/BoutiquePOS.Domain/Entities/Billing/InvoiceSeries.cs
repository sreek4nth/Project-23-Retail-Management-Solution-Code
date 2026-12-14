using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Billing;

public class InvoiceSeries : TenantAwareEntity
{
    public Guid StoreId { get; set; }
    public string? DeviceId { get; set; }
    
    /// <summary>e.g., "2025-26"</summary>
    public string FinancialYear { get; set; } = string.Empty; 
    
    /// <summary>e.g., "INV", "GST"</summary>
    public string SeriesCode { get; set; } = "INV"; 
    
    public string Prefix { get; set; } = "INV/";
    public int CurrentNumber { get; set; } = 0;
}
