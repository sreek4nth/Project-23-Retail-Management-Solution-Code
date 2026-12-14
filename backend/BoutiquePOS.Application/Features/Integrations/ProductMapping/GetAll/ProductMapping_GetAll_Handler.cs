using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.GetAll;

public class ProductMapping_GetAll_Handler : IRequestHandler<ProductMapping_GetAll_Query, List<ProductMapping_GetAll_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public ProductMapping_GetAll_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<List<ProductMapping_GetAll_Response>> Handle(ProductMapping_GetAll_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // Joined against ProductVariants so the UI can show a human-readable name/SKU
        // alongside the external mapping, without a second round trip.
        var query = from mapping in _context.ExternalProductMappings
                    join variant in _context.ProductVariants on mapping.ProductVariantId equals variant.Id
                    where mapping.TenantId == tenantId && mapping.IntegrationProviderId == request.IntegrationProviderId
                    select new ProductMapping_GetAll_Response(
                        mapping.Id,
                        mapping.ProductVariantId,
                        variant.Product!.Name,
                        variant.Sku,
                        mapping.ExternalProductId,
                        mapping.ExternalVariantId,
                        mapping.ExternalSku,
                        mapping.SyncStatus,
                        mapping.LastSyncedAt);

        return await query.ToListAsync(cancellationToken);
    }
}
