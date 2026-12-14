// BoutiquePOS.Application/Features/Reports/Inventory/GetStockMovementSummary_Handler.cs
// Phase 6 — Fixed: InventoryLedger.CreatedAt is DateTime (from TenantAwareEntity base).
// MovementType enum values confirmed: StockEntry, Adjustment, Sale, SaleReturn, Exchange.

using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.Inventory;

public class GetStockMovementSummary_Handler
    : IRequestHandler<GetStockMovementSummary_Query, Result<StockMovementSummaryResponse>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetStockMovementSummary_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db     = db;
        _tenant = tenant;
    }

    public async Task<Result<StockMovementSummaryResponse>> Handle(
        GetStockMovementSummary_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // ── Build date filter (CreatedAt is DateTime on base entity) ──────────
        DateTime? fromDt = request.FromDate.HasValue
            ? DateTime.SpecifyKind(request.FromDate.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc)
            : null;

        DateTime? toDt = request.ToDate.HasValue
            ? DateTime.SpecifyKind(request.ToDate.Value.ToDateTime(TimeOnly.MaxValue), DateTimeKind.Utc)
            : null;

        // ── Load ledger entries ───────────────────────────────────────────────
        var ledgerQuery = _db.InventoryLedger
            .Where(l => l.TenantId == tenantId);

        if (fromDt.HasValue)
            ledgerQuery = ledgerQuery.Where(l => l.CreatedAt >= fromDt.Value);

        if (toDt.HasValue)
            ledgerQuery = ledgerQuery.Where(l => l.CreatedAt <= toDt.Value);

        var ledgerEntries = await ledgerQuery
            .Select(l => new LedgerRow
            {
                ProductVariantId = l.ProductVariantId,
                MovementType     = l.MovementType,
                QuantityChange = (int)l.QuantityChange,
            })
            .ToListAsync(cancellationToken);

        // ── Current stock (always live — not date-filtered) ───────────────────
        var stocks = await _db.InventoryStocks
            .Where(s => s.TenantId == tenantId)
            .Select(s => new { s.ProductVariantId, s.QuantityOnHand })
            .ToListAsync(cancellationToken);

        var stockLookup = stocks.ToDictionary(s => s.ProductVariantId, s => s.QuantityOnHand);

        // ── Variant metadata ──────────────────────────────────────────────────
        var variantIds = ledgerEntries.Select(l => l.ProductVariantId).Distinct().ToList();

        var variants = await _db.ProductVariants
            .Where(v => variantIds.Contains(v.Id) && v.TenantId == tenantId)
            .Select(v => new VariantMetaRow
            {
                Id           = v.Id,
                Sku          = v.Sku,
                Size         = v.Size,
                Color        = v.Color,
                ProductName  = v.Product.Name,
                CategoryName = v.Product.Category.Name,
            })
            .ToListAsync(cancellationToken);

        var variantMeta = variants.ToDictionary(v => v.Id);

        // ── Aggregate per variant ─────────────────────────────────────────────
        var items = ledgerEntries
            .GroupBy(l => l.ProductVariantId)
            .Where(g => variantMeta.ContainsKey(g.Key))
            .Select(g =>
            {
                var meta = variantMeta[g.Key];

                var stockIn    = g.Where(l => l.MovementType == MovementType.StockEntry)
                                  .Sum(l => l.QuantityChange);
                var adjusted   = g.Where(l => l.MovementType == MovementType.Adjustment)
                                  .Sum(l => l.QuantityChange);
                var soldOut    = g.Where(l => l.MovementType == MovementType.Sale)
                                  .Sum(l => Math.Abs(l.QuantityChange));
                var returnedIn = g.Where(l => l.MovementType == MovementType.SaleReturn
                                           || l.MovementType == MovementType.Exchange)
                                  .Sum(l => l.QuantityChange);

                stockLookup.TryGetValue(g.Key, out var onHand);

                return new StockMovementSummaryItem
                {
                    ProductVariantId   = g.Key.ToString(),
                    ProductName        = meta.ProductName,
                    Sku                = meta.Sku,
                    Size               = meta.Size,
                    Color              = meta.Color,
                    CategoryName       = meta.CategoryName,
                    CurrentStockOnHand = onHand,
                    UnitsStockIn       = stockIn,
                    UnitsAdjusted      = adjusted,
                    UnitsSoldOut       = soldOut,
                    UnitsReturnedIn    = returnedIn,
                    NetMovement        = stockIn + adjusted - soldOut + returnedIn,
                };
            })
            .OrderBy(i => i.ProductName)
            .ThenBy(i => i.Sku)
            .ToList();

        return Result<StockMovementSummaryResponse>.Success(new StockMovementSummaryResponse
        {
            FromDate = request.FromDate,
            ToDate   = request.ToDate,
            Items    = items,
        });
    }

    private class LedgerRow
    {
        public Guid         ProductVariantId { get; set; }
        public MovementType MovementType     { get; set; }
        public int          QuantityChange   { get; set; }
    }

    private class VariantMetaRow
    {
        public Guid    Id           { get; set; }
        public string  Sku          { get; set; } = string.Empty;
        public string? Size         { get; set; }
        public string? Color        { get; set; }
        public string  ProductName  { get; set; } = string.Empty;
        public string  CategoryName { get; set; } = string.Empty;
    }
}