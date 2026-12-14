using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.ErrorLogs.GetAll;

public record ErrorLogs_GetAll_Query(Guid? IntegrationProviderId, bool? IsRetryable, bool IncludeResolved) : IRequest<List<ErrorLogs_GetAll_Response>>;
