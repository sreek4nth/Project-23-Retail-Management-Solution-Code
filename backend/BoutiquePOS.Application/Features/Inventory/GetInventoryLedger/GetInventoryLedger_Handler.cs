using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.GetInventoryLedger;

public class GetInventoryLedger_Handler
    : IRequestHandler<GetInventoryLedger_Query, Result<List<GetInventoryLedger_Response>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _user;

    public GetInventoryLedger_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext user)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<List<GetInventoryLedger_Response>>> Handle(
        GetInventoryLedger_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // W5.1-0a (GAP-W5-001): this C4 ledger is the whole business's stock movement (its rows have no shop).
        // Only a user who may see every shop may read it; stock by place is the per-shop screen.
        if (!await LegacyReportScope.WholeBusinessAllowedAsync(_context, tenantId, _user, cancellationToken))
            return Result<List<GetInventoryLedger_Response>>.Failure(
                LegacyReportScope.WholeBusinessOnly, LegacyReportScope.OutsideYourShops);

        var query = _context.InventoryLedger
            .Where(l => l.TenantId == tenantId)
            .Join(_context.ProductVariants.Where(v => v.TenantId == tenantId),
                  ledger => ledger.ProductVariantId,
                  variant => variant.Id,
                  (ledger, variant) => new { ledger, variant })
            .Join(_context.Products.Where(p => p.TenantId == tenantId),
                  lv => lv.variant.ProductId,
                  product => product.Id,
                  (lv, product) => new { lv.ledger, lv.variant, product });

        if (request.ProductVariantId.HasValue)
            query = query.Where(x => x.variant.Id == request.ProductVariantId.Value);

        if (request.FromDate.HasValue)
            query = query.Where(x => x.ledger.OccurredAt >= request.FromDate.Value);

        if (request.ToDate.HasValue)
            query = query.Where(x => x.ledger.OccurredAt <= request.ToDate.Value);

        var results = await query
            .OrderByDescending(x => x.ledger.OccurredAt)
            .Select(x => new GetInventoryLedger_Response
            {
                LedgerId = x.ledger.Id,
                ProductVariantId = x.variant.Id,
                Sku = x.variant.Sku,
                ProductName = x.product.Name,
                MovementType = x.ledger.MovementType,
                ReferenceId = x.ledger.ReferenceId,
                QuantityBefore = x.ledger.QuantityBefore,
                QuantityChange = x.ledger.QuantityChange,
                QuantityAfter = x.ledger.QuantityAfter,
                Reason = x.ledger.Reason,
                OccurredAt = x.ledger.OccurredAt
            })
            .ToListAsync(cancellationToken);

        return Result<List<GetInventoryLedger_Response>>.Success(results);
    }
}
