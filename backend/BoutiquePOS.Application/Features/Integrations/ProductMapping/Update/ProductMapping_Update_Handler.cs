using BoutiquePOS.Application.Common.Exceptions;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.Update;

public class ProductMapping_Update_Handler : IRequestHandler<ProductMapping_Update_Command, ProductMapping_Update_Response>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public ProductMapping_Update_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<ProductMapping_Update_Response> Handle(ProductMapping_Update_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var mapping = await _context.ExternalProductMappings
            .FirstOrDefaultAsync(m => m.Id == request.ExternalProductMappingId && m.TenantId == tenantId, cancellationToken);

        if (mapping is null)
            throw new NotFoundException("Product mapping not found.");

        mapping.ExternalProductId = request.ExternalProductId;
        mapping.ExternalVariantId = request.ExternalVariantId;
        mapping.ExternalSku = request.ExternalSku;
        mapping.SyncStatus = ProductMappingSyncStatus.NotSynced; // re-sync required after remapping

        await _context.SaveChangesAsync(cancellationToken);

        return new ProductMapping_Update_Response(mapping.Id, mapping.ExternalSku);
    }
}
