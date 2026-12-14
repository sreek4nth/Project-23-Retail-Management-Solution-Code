using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Tax;

public class HsnCode : TenantAwareEntity
{
    public string  Code           { get; set; } = string.Empty;
    public string  Description    { get; set; } = string.Empty;
    public decimal GstRatePercent { get; set; }
    public bool    IsActive       { get; set; } = true;

    public ICollection<ProductTaxMapping> ProductTaxMappings { get; set; }
        = new List<ProductTaxMapping>();
}