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
    private readonly ICurrentUserContext _user;

    public GetInventoryValuation_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext user)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<GetInventoryValuation_Response>> Handle(
        GetInventoryValuation_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // W5.1-0a (GAP-W5-001): this C4 valuation is the whole business's stock at cost. It needs a user who
        // may see every shop and may see cost (stock by place is the per-shop screen).
        if (!await LegacyReportScope.WholeBusinessAllowedAsync(_context, tenantId, _user, cancellationToken)
            || !await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewCostAsync(
                   _context, tenantId, _user.UserId, _user.Role, cancellationToken))
            return Result<GetInventoryValuation_Response>.Failure(
                LegacyReportScope.WholeBusinessOnly + " It also shows cost.", LegacyReportScope.OutsideYourShops);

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
