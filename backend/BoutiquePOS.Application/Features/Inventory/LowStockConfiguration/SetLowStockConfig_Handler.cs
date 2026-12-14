using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.LowStockConfiguration;

public class SetLowStockConfig_Handler
    : IRequestHandler<SetLowStockConfig_Command, Result<SetLowStockConfig_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public SetLowStockConfig_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<SetLowStockConfig_Response>> Handle(
        SetLowStockConfig_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var variantExists = await _context.ProductVariants
            .AnyAsync(v => v.Id == request.ProductVariantId &&
                           v.TenantId == tenantId &&
                           v.IsActive,
                      cancellationToken);

        if (!variantExists)
            return Result<SetLowStockConfig_Response>.Failure(
                "Product variant not found or is inactive.");

        var existing = await _context.LowStockConfigurations
            .FirstOrDefaultAsync(c => c.TenantId == tenantId &&
                                       c.ProductVariantId == request.ProductVariantId,
                                 cancellationToken);

        bool isNew = existing is null;
        var now = DateTime.UtcNow;

        if (isNew)
        {
            existing = new Domain.Entities.Inventory.LowStockConfiguration
            {
                TenantId = tenantId,
                ProductVariantId = request.ProductVariantId,
                ThresholdQuantity = request.ThresholdQuantity
            };
            _context.LowStockConfigurations.Add(existing);
        }
        else
        {
            existing.ThresholdQuantity = request.ThresholdQuantity;
            existing.UpdatedAt = now;
        }

        await _context.SaveChangesAsync(cancellationToken);

        return Result<SetLowStockConfig_Response>.Success(new SetLowStockConfig_Response
        {
            Id = existing.Id,
            ProductVariantId = existing.ProductVariantId,
            ThresholdQuantity = existing.ThresholdQuantity,
            IsNew = isNew,
            UpdatedAt = existing.UpdatedAt ?? existing.CreatedAt
        });
    }
}
