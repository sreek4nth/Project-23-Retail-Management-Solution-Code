using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.GetCurrentStock;

public class GetCurrentStock_Handler : IRequestHandler<GetCurrentStock_Query, Result<List<GetCurrentStock_Response>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _user;

    public GetCurrentStock_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext user)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<List<GetCurrentStock_Response>>> Handle(
        GetCurrentStock_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var query = _context.InventoryStocks
            .Where(s => s.TenantId == tenantId)
            .Join(_context.ProductVariants.Where(v => v.TenantId == tenantId && v.IsActive),
                  stock => stock.ProductVariantId,
                  variant => variant.Id,
                  (stock, variant) => new { stock, variant })
            .Join(_context.Products.Where(p => p.TenantId == tenantId && p.IsActive),
                  sv => sv.variant.ProductId,
                  product => product.Id,
                  (sv, product) => new { sv.stock, sv.variant, product });

        if (request.ProductVariantId.HasValue)
            query = query.Where(x => x.variant.Id == request.ProductVariantId.Value);

        if (request.ProductId.HasValue)
            query = query.Where(x => x.product.Id == request.ProductId.Value);

        var results = await query
            .OrderBy(x => x.product.Name)
            .ThenBy(x => x.variant.Sku)
            .Select(x => new GetCurrentStock_Response
            {
                InventoryStockId = x.stock.Id,
                ProductVariantId = x.variant.Id,
                Sku = x.variant.Sku,
                Size = x.variant.Size,
                Color = x.variant.Color,
                ProductId = x.product.Id,
                ProductName = x.product.Name,
                CategoryId = x.product.CategoryId,
                CategoryName = x.product.Category.Name,
                BrandId = x.product.BrandId,
                BrandName = x.product.Brand != null ? x.product.Brand.Name : null,
                QuantityOnHand = x.stock.QuantityOnHand,
                CostPrice = (decimal?)x.variant.CostPrice,
                InventoryValue = (decimal?)(x.stock.QuantityOnHand * x.variant.CostPrice),
                LastUpdatedAt = x.stock.LastUpdatedAt
            })
            .ToListAsync(cancellationToken);

        // W2 slice 3 (GAP-W1-024): cost and stock value are left out for users who may not see cost.
        if (!await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewCostAsync(_context, tenantId, _user.UserId, _user.Role, cancellationToken))
            results.ForEach(r => { r.CostPrice = null; r.InventoryValue = null; });

        return Result<List<GetCurrentStock_Response>>.Success(results);
    }
}
