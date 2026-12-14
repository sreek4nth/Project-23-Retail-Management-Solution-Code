using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.TestConnection;

public record TestConnection_Command(Guid IntegrationProviderId) : IRequest<TestConnection_Response>;
