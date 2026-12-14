using BoutiquePOS.Application.Common.Exceptions;
using BoutiquePOS.Domain.Entities.Integrations;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.Create;

public class ProductMapping_Create_Handler : IRequestHandler<ProductMapping_Create_Command, ProductMapping_Create_Response>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public ProductMapping_Create_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<ProductMapping_Create_Response> Handle(ProductMapping_Create_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var providerExists = await _context.IntegrationProviders
            .AnyAsync(p => p.Id == request.IntegrationProviderId && p.TenantId == tenantId, cancellationToken);
        if (!providerExists)
            throw new NotFoundException("Integration provider not found.");

        var alreadyMapped = await _context.ExternalProductMappings.AnyAsync(m =>
            m.IntegrationProviderId == request.IntegrationProviderId &&
            m.ProductVariantId == request.ProductVariantId, cancellationToken);
        if (alreadyMapped)
        {
            throw new ValidationException(new[]
            {
                new ValidationFailure("ProductVariantId", "This product variant is already mapped for the selected provider.")
            });
        }

        var mapping = new ExternalProductMapping
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            IntegrationProviderId = request.IntegrationProviderId,
            ProductVariantId = request.ProductVariantId,
            ExternalProductId = request.ExternalProductId,
            ExternalVariantId = request.ExternalVariantId,
            ExternalSku = request.ExternalSku,
            SyncStatus = ProductMappingSyncStatus.NotSynced
        };

        _context.ExternalProductMappings.Add(mapping);
        await _context.SaveChangesAsync(cancellationToken);

        return new ProductMapping_Create_Response(mapping.Id, mapping.ProductVariantId, mapping.ExternalSku);
    }
}
