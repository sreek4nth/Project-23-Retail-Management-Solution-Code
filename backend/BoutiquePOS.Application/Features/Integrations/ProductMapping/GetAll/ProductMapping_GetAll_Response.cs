using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.GetAll;

public record ProductMapping_GetAll_Response(
    Guid ExternalProductMappingId,
    Guid ProductVariantId,
    string ProductName,
    string Sku,
    string ExternalProductId,
    string ExternalVariantId,
    string ExternalSku,
    ProductMappingSyncStatus SyncStatus,
    DateTime? LastSyncedAt
);
