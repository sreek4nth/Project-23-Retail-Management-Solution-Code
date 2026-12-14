using BoutiquePOS.Domain.Common;
namespace BoutiquePOS.Domain.Entities.Integrations;
public class ExternalOrderItem : TenantAwareEntity
{
    public Guid ExternalOrderId { get; set; }
    public ExternalOrder? ExternalOrder { get; set; }
    public string ExternalProductId { get; set; } = string.Empty;
    public string ExternalVariantId { get; set; } = string.Empty;
    public Guid? ProductVariantId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
}
