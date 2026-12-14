using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Integrations;

// One row per sync run (manually triggered in Phase 10 — no scheduler).
public class IntegrationSyncLog : TenantAwareEntity
{
    public Guid IntegrationProviderId { get; set; }
    public IntegrationProvider? IntegrationProvider { get; set; }

    public SyncType SyncType { get; set; }
    public SyncStatus Status { get; set; }

    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public int ItemsProcessed { get; set; }
    public int ItemsFailed { get; set; }
    public string? Summary { get; set; }

    public ICollection<IntegrationErrorLog> Errors { get; set; } = new List<IntegrationErrorLog>();
}
