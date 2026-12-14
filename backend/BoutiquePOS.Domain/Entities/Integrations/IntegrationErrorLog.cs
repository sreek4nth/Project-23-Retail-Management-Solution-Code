using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Integrations;

public class IntegrationErrorLog : TenantAwareEntity
{
    public Guid? IntegrationSyncLogId { get; set; }
    public IntegrationSyncLog? IntegrationSyncLog { get; set; }

    public Guid IntegrationProviderId { get; set; }
    public IntegrationProvider? IntegrationProvider { get; set; }

    public string ErrorCode { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;

    // e.g. the SKU, external order id, or mapping id that failed — lets the UI
    // deep-link "retry" to the specific item rather than the whole sync run.
    public string? EntityReference { get; set; }

    public bool IsRetryable { get; set; }
    public int RetryCount { get; set; }
    public DateTime? ResolvedAt { get; set; }
}
