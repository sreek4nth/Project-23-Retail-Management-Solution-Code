using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.GetLowStock;

public class GetLowStock_Handler : IRequestHandler<GetLowStock_Query, Result<List<GetLowStock_Response>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public GetLowStock_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<List<GetLowStock_Response>>> Handle(
        GetLowStock_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var results = await _context.LowStockConfigurations
            .Where(c => c.TenantId == tenantId)
            .Join(_context.InventoryStocks.Where(s => s.TenantId == tenantId),
                  config => config.ProductVariantId,
                  stock => stock.ProductVariantId,
                  (config, stock) => new { config, stock })
            .Where(x => x.stock.QuantityOnHand <= x.config.ThresholdQuantity)
            .Join(_context.ProductVariants.Where(v => v.TenantId == tenantId && v.IsActive),
                  cs => cs.config.ProductVariantId,
                  variant => variant.Id,
                  (cs, variant) => new { cs.config, cs.stock, variant })
            .Join(_context.Products.Where(p => p.TenantId == tenantId && p.IsActive),
                  csv => csv.variant.ProductId,
                  product => product.Id,
                  (csv, product) => new GetLowStock_Response
                  {
                      ProductVariantId = csv.variant.Id,
                      Sku = csv.variant.Sku,
                      Size = csv.variant.Size,
                      Color = csv.variant.Color,
                      ProductName = product.Name,
                      QuantityOnHand = csv.stock.QuantityOnHand,
                      ThresholdQuantity = csv.config.ThresholdQuantity,
                      Shortfall = csv.config.ThresholdQuantity - csv.stock.QuantityOnHand
                  })
            .OrderByDescending(x => x.Shortfall)
            .ToListAsync(cancellationToken);

        return Result<List<GetLowStock_Response>>.Success(results);
    }
}
