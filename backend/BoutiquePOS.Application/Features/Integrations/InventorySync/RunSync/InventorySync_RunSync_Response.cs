namespace BoutiquePOS.Application.Features.Integrations.InventorySync.RunSync;

public record InventorySync_RunSync_Response(
    Guid IntegrationSyncLogId,
    int ItemsProcessed,
    int ItemsFailed,
    string Summary
);
