namespace BoutiquePOS.Domain.Enums;

// Sync status of an individual ExternalProductMapping row (distinct from IntegrationSyncLog's
// run-level SyncStatus above).
public enum ProductMappingSyncStatus
{
    NotSynced = 1,
    Synced = 2,
    Failed = 3
}
