using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.GetAll;

public record ProductMapping_GetAll_Query(Guid IntegrationProviderId) : IRequest<List<ProductMapping_GetAll_Response>>;
