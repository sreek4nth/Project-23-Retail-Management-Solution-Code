using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Integrations;

// Maps one BoutiquePOS ProductVariant to its counterpart on an external channel.
// BoutiquePOS stock/price always wins; this row is only a translation lookup.
public class ExternalProductMapping : TenantAwareEntity
{
    public Guid IntegrationProviderId { get; set; }
    public IntegrationProvider? IntegrationProvider { get; set; }

    public Guid ProductVariantId { get; set; }

    public string ExternalProductId { get; set; } = string.Empty;
    public string ExternalVariantId { get; set; } = string.Empty;
    public string ExternalSku { get; set; } = string.Empty;

    public DateTime? LastSyncedAt { get; set; }
    public ProductMappingSyncStatus SyncStatus { get; set; } = ProductMappingSyncStatus.NotSynced;
}
