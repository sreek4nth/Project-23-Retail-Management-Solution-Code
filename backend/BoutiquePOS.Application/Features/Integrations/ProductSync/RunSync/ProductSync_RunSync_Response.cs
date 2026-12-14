namespace BoutiquePOS.Application.Features.Integrations.ProductSync.RunSync;

public record ProductSync_RunSync_Response(
    Guid IntegrationSyncLogId,
    int ItemsProcessed,
    int ItemsFailed,
    string Summary
);
