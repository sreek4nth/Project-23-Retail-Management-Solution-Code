using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Integrations.SyncLogs.GetAll;

public record SyncLogs_GetAll_Response(
    Guid IntegrationSyncLogId,
    string ProviderDisplayName,
    SyncType SyncType,
    SyncStatus Status,
    DateTime StartedAt,
    DateTime? CompletedAt,
    int ItemsProcessed,
    int ItemsFailed,
    string? Summary
);
