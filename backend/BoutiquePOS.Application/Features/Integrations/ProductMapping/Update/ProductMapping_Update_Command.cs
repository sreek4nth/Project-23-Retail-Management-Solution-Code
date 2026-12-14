using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.Update;

public record ProductMapping_Update_Command(
    Guid ExternalProductMappingId,
    string ExternalProductId,
    string ExternalVariantId,
    string ExternalSku
) : IRequest<ProductMapping_Update_Response>;
