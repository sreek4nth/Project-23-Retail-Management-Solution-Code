using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Integrations;

// Generic config-level mapping (e.g. BoutiquePOS category -> Shopify product type,
// BoutiquePOS store location -> Shopify location id). Not for per-product mapping;
// see ExternalProductMapping for that.
public class IntegrationMapping : TenantAwareEntity
{
    public Guid IntegrationProviderId { get; set; }
    public IntegrationProvider? IntegrationProvider { get; set; }

    public IntegrationMappingType MappingType { get; set; }
    public string LocalKey { get; set; } = string.Empty;
    public string RemoteKey { get; set; } = string.Empty;
}
