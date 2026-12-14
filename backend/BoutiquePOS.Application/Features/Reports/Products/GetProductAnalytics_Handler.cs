// BoutiquePOS.Application/Features/Reports/Products/GetProductAnalytics_Handler.cs
// Phase 6 — FINAL. Confirmed entity shapes:
//   SaleReturnItem: ReturnQuantity, LineTotal (NOT RefundAmount), ProductVariantId
//   SaleReturn: ReturnDate (DateTime), TenantId, TotalRefundableAmount
//   SaleItem → Sale → Invoice (InvoiceDate DateOnly) for date filter

using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.Products;

public class GetProductAnalytics_Handler
    : IRequestHandler<GetProductAnalytics_Query, Result<ProductAnalyticsResponse>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetProductAnalytics_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db     = db;
        _tenant = tenant;
    }

    public async Task<Result<ProductAnalyticsResponse>> Handle(
        GetProductAnalytics_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var from     = request.FromDate;
        var to       = request.ToDate;
        var topN     = request.TopN > 0 ? request.TopN : 10;

        var fromDt = DateTime.SpecifyKind(from.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
        var toDt   = DateTime.SpecifyKind(to.ToDateTime(TimeOnly.MaxValue), DateTimeKind.Utc);

        // ── Sale items in range ───────────────────────────────────────────────
        var saleItems = await _db.SaleItems
            .Where(si => si.TenantId == tenantId
                      && si.Sale.VoidedAt == null // C4 P0-5
                      && si.Sale.Invoice != null
                      && si.Sale.Invoice.InvoiceDate >= from
                      && si.Sale.Invoice.InvoiceDate <= to)
            .Select(si => new SaleItemRow
            {
                ProductVariantId = si.ProductVariantId,
                Quantity = (int)si.Quantity,
                LineTotal        = si.UnitPrice * si.Quantity,
                VariantSku       = si.ProductVariant.Sku,
                VariantSize      = si.ProductVariant.Size,
                VariantColor     = si.ProductVariant.Color,
                ProductId        = si.ProductVariant.Product.Id,
                ProductName      = si.ProductVariant.Product.Name,
                ProductCode      = si.ProductVariant.Product.ProductCode,
                CategoryId       = si.ProductVariant.Product.Category.Id,
                CategoryName     = si.ProductVariant.Product.Category.Name,
            })
            .ToListAsync(cancellationToken);

        // ── Return items in range (use LineTotal not RefundAmount) ────────────
        // Filter by SaleReturn.TenantId (SaleReturnItem has no direct TenantId query needed
        // — it inherits TenantAwareEntity but we filter via navigation for safety)
        var returnItems = await _db.SaleReturnItems
            .Where(ri => ri.SaleReturn.TenantId == tenantId
                      && ri.SaleReturn.ReturnDate >= fromDt
                      && ri.SaleReturn.ReturnDate <= toDt)
            .Select(ri => new ReturnItemRow
            {
                ProductVariantId = ri.ProductVariantId,
                ReturnQuantity = (int)ri.ReturnQuantity,
                LineTotal        = ri.LineTotal,   // confirmed: LineTotal = ReturnQty × UnitPrice
            })
            .ToListAsync(cancellationToken);

        var totalGross = saleItems.Sum(si => si.LineTotal);
        if (totalGross == 0) totalGross = 1;

        // ── Return lookup by variant ──────────────────────────────────────────
        var returnByVariant = returnItems
            .GroupBy(ri => ri.ProductVariantId)
            .ToDictionary(
                g => g.Key,
                g => (Units: g.Sum(r => r.ReturnQuantity), Value: g.Sum(r => r.LineTotal)));

        // ── Product aggregation ───────────────────────────────────────────────
        var productGroups = saleItems
            .GroupBy(si => si.ProductId)
            .Select(g =>
            {
                var gross     = g.Sum(si => si.LineTotal);
                var unitsSold = g.Sum(si => si.Quantity);
                var retUnits  = g.Sum(si =>
                    returnByVariant.TryGetValue(si.ProductVariantId, out var r) ? r.Units : 0);
                var retVal    = g.Sum(si =>
                    returnByVariant.TryGetValue(si.ProductVariantId, out var r) ? r.Value : 0m);
                var first = g.First();

                return new ProductPerformanceItem
                {
                    ProductId       = first.ProductId.ToString(),
                    ProductName     = first.ProductName,
                    ProductCode     = first.ProductCode,
                    CategoryName    = first.CategoryName,
                    UnitsSold       = unitsSold,
                    UnitsReturned   = retUnits,
                    NetUnitsSold    = unitsSold - retUnits,
                    GrossRevenue    = gross,
                    ReturnValue     = retVal,
                    NetRevenue      = gross - retVal,
                    RevenueSharePct = Math.Round(gross / totalGross * 100, 2),
                };
            })
            .ToList();

        var topProducts = productGroups
            .OrderByDescending(p => p.NetRevenue)
            .Take(topN)
            .ToList();

        // ── Slow movers ───────────────────────────────────────────────────────
        var soldProductIds = new HashSet<Guid>(saleItems.Select(si => si.ProductId));

        var allActive = await _db.Products
            .Where(p => p.TenantId == tenantId && p.IsActive)
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.ProductCode,
                CategoryName = p.Category.Name,
            })
            .ToListAsync(cancellationToken);

        var slowProducts = allActive
            .Where(p => !soldProductIds.Contains(p.Id))
            .Select(p => new ProductPerformanceItem
            {
                ProductId    = p.Id.ToString(),
                ProductName  = p.Name,
                ProductCode  = p.ProductCode,
                CategoryName = p.CategoryName,
            })
            .Take(topN)
            .ToList();

        // ── Category performance ──────────────────────────────────────────────
        var categoryPerformance = saleItems
            .GroupBy(si => si.CategoryId)
            .Select(g =>
            {
                var gross  = g.Sum(si => si.LineTotal);
                var retVal = g.Sum(si =>
                    returnByVariant.TryGetValue(si.ProductVariantId, out var r) ? r.Value : 0m);
                var first  = g.First();
                return new CategoryPerformanceItem
                {
                    CategoryId      = first.CategoryId.ToString(),
                    CategoryName    = first.CategoryName,
                    ProductCount    = g.Select(si => si.ProductId).Distinct().Count(),
                    UnitsSold       = g.Sum(si => si.Quantity),
                    GrossRevenue    = gross,
                    NetRevenue      = gross - retVal,
                    RevenueSharePct = Math.Round(gross / totalGross * 100, 2),
                };
            })
            .OrderByDescending(c => c.NetRevenue)
            .ToList();

        // ── Variant performance ───────────────────────────────────────────────
        var variantPerformance = saleItems
            .GroupBy(si => si.ProductVariantId)
            .Select(g =>
            {
                var gross = g.Sum(si => si.LineTotal);
                returnByVariant.TryGetValue(g.Key, out var ret);
                var first = g.First();
                return new VariantPerformanceItem
                {
                    ProductVariantId = g.Key.ToString(),
                    ProductName      = first.ProductName,
                    Sku              = first.VariantSku,
                    Size             = first.VariantSize,
                    Color            = first.VariantColor,
                    UnitsSold        = g.Sum(si => si.Quantity),
                    NetUnitsSold     = g.Sum(si => si.Quantity) - ret.Units,
                    NetRevenue       = gross - ret.Value,
                };
            })
            .OrderByDescending(v => v.NetRevenue)
            .Take(topN * 2)
            .ToList();

        return Result<ProductAnalyticsResponse>.Success(new ProductAnalyticsResponse
        {
            FromDate            = from,
            ToDate              = to,
            TopProducts         = topProducts,
            SlowProducts        = slowProducts,
            CategoryPerformance = categoryPerformance,
            VariantPerformance  = variantPerformance,
        });
    }

    private class SaleItemRow
    {
        public Guid    ProductVariantId { get; set; }
        public int     Quantity         { get; set; }
        public decimal LineTotal        { get; set; }
        public string  VariantSku       { get; set; } = string.Empty;
        public string? VariantSize      { get; set; }
        public string? VariantColor     { get; set; }
        public Guid    ProductId        { get; set; }
        public string  ProductName      { get; set; } = string.Empty;
        public string  ProductCode      { get; set; } = string.Empty;
        public Guid    CategoryId       { get; set; }
        public string  CategoryName     { get; set; } = string.Empty;
    }

    private class ReturnItemRow
    {
        public Guid    ProductVariantId { get; set; }
        public int     ReturnQuantity   { get; set; }
        public decimal LineTotal        { get; set; }
    }
}