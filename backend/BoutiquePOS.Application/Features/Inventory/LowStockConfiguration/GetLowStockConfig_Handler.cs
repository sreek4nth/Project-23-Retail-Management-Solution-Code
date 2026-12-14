using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.LowStockConfiguration;

public class GetLowStockConfig_Handler
    : IRequestHandler<GetLowStockConfig_Query, Result<GetLowStockConfig_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public GetLowStockConfig_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<GetLowStockConfig_Response>> Handle(
        GetLowStockConfig_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var config = await _context.LowStockConfigurations
            .Where(c => c.TenantId == tenantId &&
                        c.ProductVariantId == request.ProductVariantId)
            .Select(c => new GetLowStockConfig_Response
            {
                Id = c.Id,
                ProductVariantId = c.ProductVariantId,
                ThresholdQuantity = c.ThresholdQuantity,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (config is null)
            return Result<GetLowStockConfig_Response>.Failure(
                "No low stock threshold has been configured for this variant.");

        return Result<GetLowStockConfig_Response>.Success(config);
    }
}
