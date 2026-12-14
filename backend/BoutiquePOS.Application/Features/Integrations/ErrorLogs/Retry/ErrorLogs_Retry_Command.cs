using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.ErrorLogs.Retry;

public record ErrorLogs_Retry_Command(Guid IntegrationErrorLogId) : IRequest<ErrorLogs_Retry_Response>;
