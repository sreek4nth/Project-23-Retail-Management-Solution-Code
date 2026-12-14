namespace BoutiquePOS.Application.Features.Integrations.ErrorLogs.GetAll;

public record ErrorLogs_GetAll_Response(
    Guid IntegrationErrorLogId,
    Guid? IntegrationSyncLogId,
    string ProviderDisplayName,
    string ErrorCode,
    string ErrorMessage,
    string? EntityReference,
    bool IsRetryable,
    int RetryCount,
    DateTime? ResolvedAt,
    DateTime CreatedAt
);
