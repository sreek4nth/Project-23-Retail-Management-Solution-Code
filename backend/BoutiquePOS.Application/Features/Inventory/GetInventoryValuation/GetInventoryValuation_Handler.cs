using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.GetInventoryValuation;

public class GetInventoryValuation_Handler
    : IRequestHandler<GetInventoryValuation_Query, Result<GetInventoryValuation_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public GetInventoryValuation_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<GetInventoryValuation_Response>> Handle(
        GetInventoryValuation_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var lineItems = await _context.InventoryStocks
            .Where(s => s.TenantId == tenantId && s.QuantityOnHand > 0)
            .Join(_context.ProductVariants.Where(v => v.TenantId == tenantId && v.IsActive),
                  stock => stock.ProductVariantId,
                  variant => variant.Id,
                  (stock, variant) => new { stock, variant })
            .Join(_context.Products.Where(p => p.TenantId == tenantId && p.IsActive),
                  sv => sv.variant.ProductId,
                  product => product.Id,
                  (sv, product) => new ValuationLineItem
                  {
                      ProductVariantId = sv.variant.Id,
                      Sku = sv.variant.Sku,
                      ProductName = product.Name,
                      Size = sv.variant.Size,
                      Color = sv.variant.Color,
                      QuantityOnHand = sv.stock.QuantityOnHand,
                      CostPrice = sv.variant.CostPrice,
                      LineValue = sv.stock.QuantityOnHand * sv.variant.CostPrice
                  })
            .OrderBy(x => x.ProductName)
            .ToListAsync(cancellationToken);

        var response = new GetInventoryValuation_Response
        {
            TotalInventoryValue = lineItems.Sum(x => x.LineValue),
            TotalSkus = lineItems.Count,
            TotalUnits = lineItems.Sum(x => x.QuantityOnHand),
            LineItems = lineItems
        };

        return Result<GetInventoryValuation_Response>.Success(response);
    }
}
