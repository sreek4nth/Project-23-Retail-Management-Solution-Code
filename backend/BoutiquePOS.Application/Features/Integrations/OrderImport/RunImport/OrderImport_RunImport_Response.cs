namespace BoutiquePOS.Application.Features.Integrations.OrderImport.RunImport;

public record OrderImport_RunImport_Response(
    Guid IntegrationSyncLogId,
    int ItemsProcessed,
    int ItemsFailed,
    string Summary
);
