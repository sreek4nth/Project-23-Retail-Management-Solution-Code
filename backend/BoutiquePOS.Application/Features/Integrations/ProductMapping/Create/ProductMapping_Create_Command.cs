using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.Create;

public record ProductMapping_Create_Command(
    Guid IntegrationProviderId,
    Guid ProductVariantId,
    string ExternalProductId,
    string ExternalVariantId,
    string ExternalSku
) : IRequest<ProductMapping_Create_Response>;
