using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Inventory;

// W2 slice 8a (NR-14; check W2-03): places sellable stock at shops and godowns.
//   - Only for groups that have an active shop; otherwise nothing is placed (C4 behaviour).
//   - Default place = the first active shop by code. An item's stock is placed there the first
//     time it moves after shops exist ("Opening" row = company quantity before that movement).
//   - Sale, sale return, exchange and sale void movements go to the shop of the bill; an approved
//     stock count adjusts stock at the counted place (W2-8c); all other
//     sellable movements (stock entry, goods receipt, adjustment, purchase return, damage,
//     reinstatement) go to the default place.
//   - Places are updated with an atomic upsert inside the posting transaction, so the sum over
//     places equals the company quantity. A shop may go below zero (selling is still checked
//     against the company quantity; stopping a sale on shop stock is a customer rule, not set).
//   - W3 slice 1 (GAP-W2-009): a goods receipt adds stock at the shop or godown chosen on the receipt;
//     W3 slice 2: a purchase return of that receipt takes the stock from the same place.
public sealed record StockPlace(StockLocationKind Kind, Guid LocationId, Guid ShopId);

public static class StockPlacementService
{
    public const string OpeningSource = "Opening";
    public const string TransferSource = "Transfer";

    // W6-1b: a posting may name the exact place of one ledger row (opening stock at a chosen shop or godown).
    // Set around the SaveChanges that adds the row; the place is then stored on its location movement.
    private static readonly AsyncLocal<Dictionary<Guid, StockPlace>?> PlaceOverrides = new();

    public static async Task<T> WithPlacesAsync<T>(IReadOnlyDictionary<Guid, StockPlace> places, Func<Task<T>> save)
    {
        var previous = PlaceOverrides.Value;
        var map = previous is null ? new Dictionary<Guid, StockPlace>() : new Dictionary<Guid, StockPlace>(previous);
        foreach (var (ledgerId, place) in places) map[ledgerId] = place;
        PlaceOverrides.Value = map;
        try { return await save(); }
        finally { PlaceOverrides.Value = previous; }
    }

    public static async Task<StockPlace?> DefaultPlaceAsync(IAppDbContext db, Guid tenantId, CancellationToken ct = default)
    {
        var shop = await db.Shops.AsNoTracking().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId && s.IsActive)
            .OrderBy(s => s.Code).ThenBy(s => s.Id)
            .Select(s => new { s.Id })
            .FirstOrDefaultAsync(ct);
        return shop is null ? null : new StockPlace(StockLocationKind.Shop, shop.Id, shop.Id);
    }

    // Shop or godown (active, this tenant) as a place; null if not found.
    public static async Task<StockPlace?> FindPlaceAsync(IAppDbContext db, Guid tenantId, StockLocationKind kind, Guid id, CancellationToken ct = default)
    {
        if (kind == StockLocationKind.Shop)
        {
            var ok = await db.Shops.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(s => s.TenantId == tenantId && s.Id == id && s.IsActive, ct);
            return ok ? new StockPlace(kind, id, id) : null;
        }
        var godown = await db.Godowns.AsNoTracking().IgnoreQueryFilters()
            .Where(g => g.TenantId == tenantId && g.Id == id && g.IsActive)
            .Select(g => new { g.ShopId })
            .FirstOrDefaultAsync(ct);
        return godown is null ? null : new StockPlace(kind, id, godown.ShopId);
    }

    // Places the given ledger rows (called after they were saved, in the same transaction).
    // Returns true when movement rows were added (the caller saves them).
    public static async Task<bool> PlaceLedgerAsync(IAppDbContext db, IReadOnlyList<InventoryLedger> ledgers, CancellationToken ct = default)
    {
        var moving = ledgers.Where(l => l.QuantityChange != 0m).ToList();
        if (moving.Count == 0) return false;
        var tenantId = moving[0].TenantId;
        var place = await DefaultPlaceAsync(db, tenantId, ct);
        if (place is null) return false;

        // Fixed order (item, then place) so two postings never wait on each other in a cycle.
        var resolved = new List<(InventoryLedger Ledger, StockPlace Place)>();
        foreach (var ledger in moving)
            resolved.Add((ledger, await PlaceForLedgerAsync(db, tenantId, ledger, place, ct)));

        foreach (var group in resolved.GroupBy(r => r.Ledger.ProductVariantId).OrderBy(g => g.Key))
        {
            // Company quantity before this batch = current company quantity - this batch's changes.
            var company = await CompanyQuantityAsync(db, tenantId, group.Key, ct);
            var before = company - group.Sum(r => r.Ledger.QuantityChange);
            await EnsurePlacedAsync(db, tenantId, group.Key, place, before, group.First().Ledger.CreatedByUserId, ct,
                // 1 ms earlier than the first movement: PostgreSQL keeps microseconds, so a 1-tick
                // (100 ns) step was lost and both rows got the same time.
                group.Min(r => r.Ledger.OccurredAt).AddMilliseconds(-1));

            foreach (var (ledger, at) in group.OrderBy(r => r.Place.LocationId))
            {
                var after = await AddAsync(db, tenantId, ledger.ProductVariantId, at, ledger.QuantityChange, ct);
                db.LocationStockMovements.Add(new LocationStockMovement
                {
                    TenantId = tenantId,
                    ProductVariantId = ledger.ProductVariantId,
                    LocationKind = at.Kind,
                    LocationId = at.LocationId,
                    QuantityChange = ledger.QuantityChange,
                    QuantityAfter = after,
                    Source = ledger.MovementType.ToString(),
                    ReferenceId = ledger.ReferenceId,
                    InventoryLedgerId = ledger.Id,
                    Note = Cut(ledger.Reason, 300),
                    CreatedByUserId = ledger.CreatedByUserId,
                    OccurredAt = ledger.OccurredAt,
                });
            }
        }
        return true;
    }

    // First placement of an item: all its company stock is at the default place.
    public static async Task EnsurePlacedAsync(IAppDbContext db, Guid tenantId, Guid variantId, StockPlace defaultPlace,
        decimal companyQuantity, Guid userId, CancellationToken ct = default, DateTime? at = null)
    {
        var anyPlace = await db.LocationStocks.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(s => s.TenantId == tenantId && s.ProductVariantId == variantId, ct);
        if (anyPlace) return;

        var now = DateTime.UtcNow;
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO location_stocks (""Id"", ""CreatedAt"", ""TenantId"", ""ProductVariantId"", ""LocationKind"", ""LocationId"", ""ShopId"", ""QuantityOnHand"", ""LastUpdatedAt"")
            VALUES ({Guid.NewGuid()}, {now}, {tenantId}, {variantId}, {defaultPlace.Kind.ToString()}, {defaultPlace.LocationId}, {defaultPlace.ShopId}, {companyQuantity}, {now})
            ON CONFLICT (""TenantId"", ""ProductVariantId"", ""LocationKind"", ""LocationId"") DO NOTHING", ct);
        if (inserted == 1 && companyQuantity != 0m)
            db.LocationStockMovements.Add(new LocationStockMovement
            {
                TenantId = tenantId,
                ProductVariantId = variantId,
                LocationKind = defaultPlace.Kind,
                LocationId = defaultPlace.LocationId,
                QuantityChange = companyQuantity,
                QuantityAfter = companyQuantity,
                Source = OpeningSource,
                Note = "Stock placed at the default place when shops started",
                CreatedByUserId = userId,
                OccurredAt = at ?? now,
            });
    }

    // Adds change at a place (row created when missing) and returns the new quantity there.
    public static async Task<decimal> AddAsync(IAppDbContext db, Guid tenantId, Guid variantId, StockPlace place, decimal change, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var kind = place.Kind.ToString();
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO location_stocks (""Id"", ""CreatedAt"", ""TenantId"", ""ProductVariantId"", ""LocationKind"", ""LocationId"", ""ShopId"", ""QuantityOnHand"", ""LastUpdatedAt"")
            VALUES ({Guid.NewGuid()}, {now}, {tenantId}, {variantId}, {kind}, {place.LocationId}, {place.ShopId}, {change}, {now})
            ON CONFLICT (""TenantId"", ""ProductVariantId"", ""LocationKind"", ""LocationId"") DO UPDATE SET
                ""QuantityOnHand"" = location_stocks.""QuantityOnHand"" + EXCLUDED.""QuantityOnHand"",
                ""LastUpdatedAt"" = EXCLUDED.""LastUpdatedAt"",
                ""UpdatedAt"" = EXCLUDED.""LastUpdatedAt""", ct);
        return (await db.Database.SqlQuery<decimal>($@"
            SELECT ""QuantityOnHand"" AS ""Value"" FROM location_stocks
            WHERE ""TenantId"" = {tenantId} AND ""ProductVariantId"" = {variantId} AND ""LocationKind"" = {kind} AND ""LocationId"" = {place.LocationId}")
            .ToListAsync(ct)).Single();
    }

    /// <summary>
    /// W5 slice 0: locks the rows of one item at two places (in a fixed order, so two movements between the same
    /// places cannot deadlock) and returns the quantity at the first place (0 when it has no row).
    /// </summary>
    public static async Task<decimal> LockAndReadAsync(IAppDbContext db, Guid tenantId, Guid variantId, StockPlace place, StockPlace other, CancellationToken ct = default)
    {
        var rows = await db.Database.SqlQuery<LockedRow>($@"
            SELECT ""LocationKind"" AS ""Kind"", ""LocationId"", ""QuantityOnHand"" FROM location_stocks
            WHERE ""TenantId"" = {tenantId} AND ""ProductVariantId"" = {variantId}
              AND ""LocationId"" IN ({place.LocationId}, {other.LocationId})
            ORDER BY ""LocationId""
            FOR UPDATE").ToListAsync(ct);
        return rows.Where(r => r.LocationId == place.LocationId && r.Kind == place.Kind.ToString()).Select(r => r.QuantityOnHand).FirstOrDefault();
    }

    public sealed class LockedRow
    {
        public string Kind { get; set; } = string.Empty;
        public Guid LocationId { get; set; }
        public decimal QuantityOnHand { get; set; }
    }

    /// <summary>The name a person knows a place by (shop or godown name, else its kind).</summary>
    public static async Task<string> PlaceNameAsync(IAppDbContext db, Guid tenantId, StockPlace place, CancellationToken ct = default)
    {
        string? name = place.Kind == StockLocationKind.Shop
            ? await db.Shops.AsNoTracking().IgnoreQueryFilters().Where(s => s.TenantId == tenantId && s.Id == place.LocationId).Select(s => s.Code + " - " + s.Name).FirstOrDefaultAsync(ct)
            : await db.Godowns.AsNoTracking().IgnoreQueryFilters().Where(g => g.TenantId == tenantId && g.Id == place.LocationId).Select(g => g.Code + " - " + g.Name).FirstOrDefaultAsync(ct);
        return name ?? place.Kind.ToString().ToLowerInvariant();
    }

    public static async Task<decimal> CompanyQuantityAsync(IAppDbContext db, Guid tenantId, Guid variantId, CancellationToken ct = default) =>
        (await db.Database.SqlQuery<decimal>($@"
            SELECT ""QuantityOnHand"" AS ""Value"" FROM inventory_stocks
            WHERE ""TenantId"" = {tenantId} AND ""ProductVariantId"" = {variantId}")
            .ToListAsync(ct)).FirstOrDefault();

    // Where a ledger movement happened: the bill's shop for sales and returns, else the default place.
    private static async Task<StockPlace> PlaceForLedgerAsync(IAppDbContext db, Guid tenantId, InventoryLedger ledger, StockPlace fallback, CancellationToken ct)
    {
        if (PlaceOverrides.Value is { } overrides && overrides.TryGetValue(ledger.Id, out var chosen)) return chosen;   // W6-1b
        Guid? shopId = null;
        switch (ledger.MovementType)
        {
            case MovementType.Sale:
                shopId = await SaleShopAsync(db, tenantId, ledger.ReferenceId, ct);
                break;
            case MovementType.SaleReturn:
            case MovementType.Exchange:
                // W4 slice 7: a return may put the goods back at a chosen place (for example the shop that delivered them).
                var back = await db.SaleReturns.AsNoTracking().IgnoreQueryFilters()
                    .Where(r => r.TenantId == tenantId && r.Id == ledger.ReferenceId && r.ReturnLocationId != null)
                    .Select(r => new { r.ReturnLocationKind, r.ReturnLocationId }).FirstOrDefaultAsync(ct);
                if (back is { ReturnLocationKind: StockLocationKind backKind, ReturnLocationId: Guid backId })
                    return await FindPlaceAsync(db, tenantId, backKind, backId, ct) ?? fallback;
                shopId = await db.SaleReturns.AsNoTracking().IgnoreQueryFilters()
                             .Where(r => r.TenantId == tenantId && r.Id == ledger.ReferenceId).Select(r => r.ShopId).FirstOrDefaultAsync(ct)
                         ?? await SaleShopAsync(db, tenantId, ledger.ReferenceId, ct);
                break;
            case MovementType.Adjustment:
                // W2 slice 8c: an approved stock count line adjusts stock at the count's place.
                var counted = await db.StockCountLines.AsNoTracking().IgnoreQueryFilters()
                    .Where(l => l.TenantId == tenantId && l.Id == ledger.ReferenceId)
                    .Join(db.StockCounts.IgnoreQueryFilters(), l => l.StockCountId, c => c.Id, (l, c) => new { c.LocationKind, c.LocationId })
                    .FirstOrDefaultAsync(ct);
                if (counted is not null)
                    return await FindPlaceAsync(db, tenantId, counted.LocationKind, counted.LocationId, ct) ?? fallback;
                break;
            case MovementType.GoodsReceipt:
                // W3 slice 1 (GAP-W2-009): a goods receipt adds stock at its receiving place.
                var received = await db.GoodsReceiptLineItems.AsNoTracking().IgnoreQueryFilters()
                    .Where(l => l.TenantId == tenantId && l.Id == ledger.ReferenceId)
                    .Join(db.GoodsReceipts.IgnoreQueryFilters(), l => l.GoodsReceiptId, g => g.Id,
                        (l, g) => new { g.ReceivingLocationKind, g.ReceivingLocationId })
                    .FirstOrDefaultAsync(ct);
                if (received is { ReceivingLocationKind: StockLocationKind kind, ReceivingLocationId: Guid placeId })
                    return await FindPlaceAsync(db, tenantId, kind, placeId, ct) ?? fallback;
                break;
            case MovementType.PurchaseReturn:
                // W3 slice 2: goods returned to the supplier leave the place where that receipt put them.
                var returnedFrom = await db.PurchaseReturnLineItems.AsNoTracking().IgnoreQueryFilters()
                    .Where(r => r.TenantId == tenantId && r.Id == ledger.ReferenceId && r.GoodsReceiptLineItemId != null)
                    .Join(db.GoodsReceiptLineItems.IgnoreQueryFilters(), r => r.GoodsReceiptLineItemId, l => (Guid?)l.Id, (r, l) => l.GoodsReceiptId)
                    .Join(db.GoodsReceipts.IgnoreQueryFilters(), id => id, g => g.Id,
                        (id, g) => new { g.ReceivingLocationKind, g.ReceivingLocationId })
                    .FirstOrDefaultAsync(ct);
                if (returnedFrom is { ReceivingLocationKind: StockLocationKind fromKind, ReceivingLocationId: Guid fromId })
                    return await FindPlaceAsync(db, tenantId, fromKind, fromId, ct) ?? fallback;
                break;
            case MovementType.SaleVoid:
                var saleId = await db.SaleVoids.AsNoTracking().IgnoreQueryFilters()
                    .Where(v => v.TenantId == tenantId && v.Id == ledger.ReferenceId).Select(v => (Guid?)v.SaleId).FirstOrDefaultAsync(ct);
                if (saleId is Guid sid) shopId = await SaleShopAsync(db, tenantId, sid, ct);
                break;
        }
        if (shopId is Guid shop && shop != fallback.LocationId)
            return await FindPlaceAsync(db, tenantId, StockLocationKind.Shop, shop, ct) ?? fallback;
        return fallback;
    }

    private static Task<Guid?> SaleShopAsync(IAppDbContext db, Guid tenantId, Guid saleId, CancellationToken ct) =>
        db.Sales.AsNoTracking().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId && s.Id == saleId).Select(s => s.ShopId).FirstOrDefaultAsync(ct);

    private static string? Cut(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];
}
