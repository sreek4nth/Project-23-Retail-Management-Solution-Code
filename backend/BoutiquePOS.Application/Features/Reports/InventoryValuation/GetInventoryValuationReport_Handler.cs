using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.InventoryValuation;

public class GetInventoryValuationReport_Handler
    : IRequestHandler<GetInventoryValuationReport_Query, Result<InventoryValuationReportResponse>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetInventoryValuationReport_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<InventoryValuationReportResponse>> Handle(
        GetInventoryValuationReport_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var stocks = await _db.InventoryStocks
            .Where(s => s.TenantId == tenantId)
            .Select(s => new InventoryValuationRow
            {
                ProductVariantId = s.ProductVariantId,
                Sku = s.ProductVariant.Sku,
                ProductName = s.ProductVariant.Product.Name,
                SellableQuantity = s.QuantityOnHand,
                AverageCost = s.AverageCost,
                SellableValue = s.TotalCostValue,
                DamagedQuantity = s.DamagedQuantity,
                DamagedValue = s.DamagedCostValue,
                QuarantinedQuantity = s.QuarantinedQuantity,
                QuarantinedValue = s.QuarantinedCostValue,
                WrittenOffQuantity = s.WrittenOffQuantity,
                WrittenOffValue = s.WrittenOffCostValue,
            })
            .ToListAsync(cancellationToken);

        var rows = stocks
            .Where(r => r.SellableQuantity != 0m || r.DamagedQuantity != 0m
                     || r.QuarantinedQuantity != 0m || r.WrittenOffQuantity != 0m)
            .OrderBy(r => r.Sku)
            .ToList();

        foreach (var r in rows)
        {
            // C4 final run (B.12): with no weighted-average cost the bucket values are
            // not real costs. Sale posting (COALESCE(AverageCost,0) x qty) and stock
            // dispositions (AverageCost ?? 0) store 0 there, which this report would
            // otherwise show as a known ₹0.00 - contrary to its own basis ("unknown is
            // never treated as zero"). Treat them as unknown.
            if (!r.AverageCost.HasValue)
            {
                if (r.SellableQuantity != 0m) r.SellableValue = null;
                if (r.DamagedQuantity != 0m) r.DamagedValue = null;
                if (r.QuarantinedQuantity != 0m) r.QuarantinedValue = null;
                if (r.WrittenOffQuantity != 0m) r.WrittenOffValue = null;
            }

            // Known only if every bucket holding stock has a cost value.
            r.CostKnown =
                (r.SellableQuantity == 0m || r.SellableValue.HasValue) &&
                (r.DamagedQuantity == 0m || r.DamagedValue.HasValue) &&
                (r.QuarantinedQuantity == 0m || r.QuarantinedValue.HasValue);
        }

        return Result<InventoryValuationReportResponse>.Success(new InventoryValuationReportResponse
        {
            AsOfUtc = DateTime.UtcNow,
            Rows = rows,
            TotalSellableValue = rows.Sum(r => r.SellableValue ?? 0m),
            TotalDamagedValue = rows.Sum(r => r.DamagedValue ?? 0m),
            TotalQuarantinedValue = rows.Sum(r => r.QuarantinedValue ?? 0m),
            TotalWrittenOffValue = rows.Sum(r => r.WrittenOffValue ?? 0m),
            UnknownCostRowCount = rows.Count(r => !r.CostKnown),
        });
    }
}