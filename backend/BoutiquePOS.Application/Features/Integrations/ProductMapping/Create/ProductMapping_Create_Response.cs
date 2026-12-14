namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.Create;

public record ProductMapping_Create_Response(
    Guid ExternalProductMappingId,
    Guid ProductVariantId,
    string ExternalSku
);
