using System.Globalization;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Application.Common.Inventory;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.OpeningData;

// ---------------------------------------------------------------------------------------------------------------
// W6-1b (W6-01; NR-23, NR-24): opening stock by place, with value. Part of the opening data import (owner only,
// preview = dry run, import saves only New rows, the same file again adds nothing).
//   - A row names an item (SKU), the shop (code; main shop when empty) and optionally one of its godowns (code),
//     the quantity in the item's base unit and the unit cost. The stock is added at exactly that place.
//   - The unit cost feeds the item's moving average cost (the same formula as a stock entry, ADR-001), so the
//     stock value is quantity x cost. The preview totals the value per legal entity of the place's shop.
//   - Opening stock is only for items that start here: an item that already has stock movements other than an
//     imported opening (for example sales, receipts, entries or an earlier catalog-import quantity) is a conflict,
//     and the file is not used to change saved stock - a stock count does that.
//   - One opening per item and place. The same row again is "already imported"; a different quantity or cost for
//     the same item and place is a conflict (nothing is changed).
//   - Each posting is an inventory ledger row (movement "StockEntry", reason "Opening stock (import) ..."), placed at
//     the chosen place by the stock placement service in the same transaction.
// ---------------------------------------------------------------------------------------------------------------
public static class OpeningStockRules
{
    public const string ReasonPrefix = "Opening stock (import)";
    public const decimal MaxQuantity = 10000000m;
    public const decimal MaxUnitCost = 10000000m;

    public sealed record StockTarget(Guid VariantId, StockPlace? Place, string PlaceLabel);

    public static async Task<OpeningRules.Plan> PlanAsync(IAppDbContext db, Guid tenantId, List<OpeningRowInput> rows, CancellationToken ct)
    {
        var plan = new OpeningRules.Plan();
        var p = plan.Response;
        p.Kind = OpeningImportKinds.OpeningStock;
        p.BatchHash = OpeningRules.BatchHash(OpeningImportKinds.OpeningStock, rows);
        p.TotalRows = rows.Count;

        var skus = rows.Select(r => OpeningRules.Clean(r.Sku)?.ToUpperInvariant()).Where(s => s is not null).Distinct().ToList();
        var variants = (await db.ProductVariants.AsNoTracking()
                .Where(v => v.TenantId == tenantId && v.IsActive)
                .Select(v => new { v.Id, v.Sku, ProductName = v.Product.Name }).ToListAsync(ct))
            .Where(v => skus.Contains(v.Sku.ToUpperInvariant()))
            .GroupBy(v => v.Sku.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.ToList());
        var variantIds = variants.Values.SelectMany(v => v).Select(v => v.Id).ToList();

        // Saved ledger rows of these items: opening imports (with their place) and anything else.
        var ledgers = await db.InventoryLedger.AsNoTracking()
            .Where(l => l.TenantId == tenantId && variantIds.Contains(l.ProductVariantId))
            .Select(l => new { l.Id, l.ProductVariantId, l.QuantityChange, l.UnitCost, l.Reason }).ToListAsync(ct);
        var openingIds = ledgers.Where(l => l.Reason.StartsWith(ReasonPrefix)).Select(l => l.Id).ToList();
        var openingPlaces = await db.LocationStockMovements.AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.InventoryLedgerId != null && openingIds.Contains(m.InventoryLedgerId.Value))
            .Select(m => new { LedgerId = m.InventoryLedgerId!.Value, m.LocationKind, m.LocationId }).ToListAsync(ct);
        var stockQty = await db.InventoryStocks.AsNoTracking()
            .Where(s => s.TenantId == tenantId && variantIds.Contains(s.ProductVariantId))
            .ToDictionaryAsync(s => s.ProductVariantId, s => s.QuantityOnHand, ct);

        var shops = await db.Shops.AsNoTracking().Where(s => s.TenantId == tenantId && s.IsActive)
            .Select(s => new { s.Id, s.Code, s.Name, s.LegalEntityId }).ToListAsync(ct);
        var godowns = await db.Godowns.AsNoTracking().Where(g => g.TenantId == tenantId && g.IsActive)
            .Select(g => new { g.Id, g.ShopId, g.Code }).ToListAsync(ct);
        var entities = await db.LegalEntities.AsNoTracking().Where(e => e.TenantId == tenantId).ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var main = await FinanceBooks.MainAsync(db, tenantId, ct);
        var seen = new HashSet<string>();
        var totals = new Dictionary<string, OpeningEntityTotal>();

        foreach (var r in rows.OrderBy(r => r.RowNumber))
        {
            plan.Inputs[r.RowNumber] = r;
            var res = new OpeningRowResult { RowNumber = r.RowNumber };
            void Bad(string m) => res.Messages.Add(m);
            var sku = OpeningRules.Clean(r.Sku)?.ToUpperInvariant();
            res.Key = sku ?? string.Empty;

            // ---- the row itself ----
            Guid? variantId = null;
            if (sku is null) Bad("SKU is required.");
            else if (!variants.TryGetValue(sku, out var found)) Bad($"No active item with SKU {sku}. Import the catalog first (without stock).");
            else if (found.Count > 1) Bad($"More than one item has SKU {sku}.");
            else { variantId = found[0].Id; res.Name = found[0].ProductName; }

            if (r.Quantity is not decimal qty) Bad("Quantity is required.");
            else if (qty <= 0m) Bad("Quantity must be greater than zero.");
            else if (decimal.Round(qty, 3) != qty) Bad("Quantity cannot have more than 3 decimal places.");
            else if (qty > MaxQuantity) Bad("Quantity exceeds the permitted maximum.");
            if (r.UnitCost is not decimal cost) Bad("Unit cost is required (it sets the stock value).");
            else if (cost < 0m) Bad("Unit cost cannot be negative.");
            else if (decimal.Round(cost, 4) != cost) Bad("Unit cost cannot have more than 4 decimal places.");
            else if (cost > MaxUnitCost) Bad("Unit cost exceeds the permitted maximum.");
            if (r.AsOfDate is not DateOnly asOf) Bad("Stock-as-of date is required.");
            else if (asOf > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) Bad("Stock-as-of date cannot be in the future.");
            if (OpeningRules.Clean(r.Reference) is { Length: > 100 }) Bad("Reference must not exceed 100 characters.");

            // ---- the place ----
            StockPlace? place = null;
            Guid? entityId = null;
            var placeLabel = "Business (no shops set up)";
            var shopCode = OpeningRules.Clean(r.ShopCode);
            var godownCode = OpeningRules.Clean(r.GodownCode);
            if (main.ShopId is null)
            {
                if (shopCode is not null || godownCode is not null) Bad("This business has no shops set up, so leave shop and godown empty.");
            }
            else
            {
                var shop = shopCode is null ? shops.FirstOrDefault(s => s.Id == main.ShopId)
                    : shops.FirstOrDefault(s => string.Equals(s.Code, shopCode, StringComparison.OrdinalIgnoreCase));
                if (shop is null) Bad($"Shop {shopCode} was not found (or is not active).");
                else
                {
                    entityId = shop.LegalEntityId;
                    if (godownCode is null) { place = new StockPlace(StockLocationKind.Shop, shop.Id, shop.Id); placeLabel = $"{shop.Code} - {shop.Name}"; }
                    else
                    {
                        var godown = godowns.FirstOrDefault(g => g.ShopId == shop.Id && string.Equals(g.Code, godownCode, StringComparison.OrdinalIgnoreCase));
                        if (godown is null) Bad($"Godown {godownCode} was not found at shop {shop.Code} (or is not active).");
                        else { place = new StockPlace(StockLocationKind.Godown, godown.Id, shop.Id); placeLabel = $"{shop.Code} / {godown.Code}"; }
                    }
                }
            }
            res.EntityName = entityId is Guid e && entities.TryGetValue(e, out var en) ? en : "Business (no shops set up)";
            res.Amount = r.Quantity is decimal q2 && r.UnitCost is decimal c2 ? decimal.Round(q2 * c2, 2) : null;
            var invalid = res.Messages.Count > 0 || variantId is null || (place is null && main.ShopId is not null);
            if (!invalid) res.Messages.Add(placeLabel);   // where the stock goes, shown on the preview

            // ---- duplicate in the file: same item and place ----
            var placeKey = place is null ? "business" : $"{place.Kind}:{place.LocationId}";
            if (invalid) res.Status = OpeningRowStatus.Invalid;
            else if (!seen.Add($"{variantId}|{placeKey}")) { res.Status = OpeningRowStatus.DuplicateInFile; Bad("The same item and place are on an earlier row of this file."); }

            // ---- against the saved stock ----
            if (res.Status.Length == 0 && variantId is Guid vid)
            {
                var own = ledgers.Where(l => l.ProductVariantId == vid).ToList();
                var openings = own.Where(l => openingIds.Contains(l.Id)).ToList();
                var atThisPlace = openings.FirstOrDefault(l => place is null
                    ? !openingPlaces.Any(m => m.LedgerId == l.Id)
                    : openingPlaces.Any(m => m.LedgerId == l.Id && m.LocationKind == place.Kind && m.LocationId == place.LocationId));
                if (atThisPlace is not null)
                {
                    if (atThisPlace.QuantityChange == r.Quantity && atThisPlace.UnitCost == r.UnitCost) res.Status = OpeningRowStatus.AlreadyImported;
                    else
                    {
                        res.Status = OpeningRowStatus.Conflict;
                        Bad($"Opening stock of {atThisPlace.QuantityChange.ToString("0.###", CultureInfo.InvariantCulture)} at {(atThisPlace.UnitCost?.ToString("0.####", CultureInfo.InvariantCulture) ?? "unknown cost")} is already saved for this item here. Nothing was changed; use a stock count to correct it.");
                    }
                }
                else if (own.Count > openings.Count || (own.Count == 0 && stockQty.TryGetValue(vid, out var onHand) && onHand != 0m))
                {
                    res.Status = OpeningRowStatus.Conflict;
                    Bad("This item already has stock or stock movements here (sales, receipts, entries or a catalog-import quantity). Opening stock is only for items that start with this import; use a stock count to correct saved stock.");
                }
                else
                {
                    res.Status = OpeningRowStatus.New;
                    plan.StockTargets[r.RowNumber] = new StockTarget(vid, place, placeLabel);
                }
            }

            if (res.Amount is decimal value && res.Status is OpeningRowStatus.New or OpeningRowStatus.AlreadyImported)
            {
                var tKey = entityId?.ToString() ?? "none";
                if (!totals.TryGetValue(tKey, out var t)) totals[tKey] = t = new OpeningEntityTotal { LegalEntityId = entityId, EntityName = res.EntityName! };
                if (res.Status == OpeningRowStatus.New) { t.NewRows++; t.NewAmount += value; }
                else { t.AlreadyImportedRows++; t.AlreadyImportedAmount += value; }
            }
            p.Rows.Add(res);
        }

        p.NewRows = p.Rows.Count(x => x.Status == OpeningRowStatus.New);
        p.AlreadyImportedRows = p.Rows.Count(x => x.Status == OpeningRowStatus.AlreadyImported);
        p.ConflictRows = p.Rows.Count(x => x.Status == OpeningRowStatus.Conflict);
        p.InvalidRows = p.Rows.Count(x => x.Status == OpeningRowStatus.Invalid);
        p.DuplicateRows = p.Rows.Count(x => x.Status == OpeningRowStatus.DuplicateInFile);
        p.EntityTotals = totals.Values.OrderBy(t => t.EntityName).ToList();
        return plan;
    }

    /// <summary>Adds one opening stock row at its place and averages its cost in. Returns an error text or null.</summary>
    public static async Task<string?> PostAsync(IAppDbContext db, Guid tenantId, Guid userId, OpeningRowInput r, StockTarget target, string reason, CancellationToken ct)
    {
        var qty = r.Quantity!.Value;
        var cost = r.UnitCost!.Value;
        var now = DateTime.UtcNow;

        // Two postings of the same item wait for each other (as a stock entry).
        await db.InventoryStocks
            .FromSqlRaw("SELECT * FROM inventory_stocks WHERE \"TenantId\" = {0} AND \"ProductVariantId\" = {1} FOR UPDATE", tenantId, target.VariantId)
            .ToListAsync(ct);
        var stock = await db.InventoryStocks.FirstOrDefaultAsync(s => s.TenantId == tenantId && s.ProductVariantId == target.VariantId, ct);

        // W6-C03: the plan was made before this row lock. Checked again under the lock: a sale, receipt, entry or
        // adjustment saved in between makes the item ineligible, and the whole import is then rolled back (the
        // handler keeps nothing of the batch). Postings that lock the same stock row after this point wait for the
        // import's transaction, so they come after the opening.
        var saved = await db.InventoryLedger.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.ProductVariantId == target.VariantId)
            .Select(l => new { l.QuantityChange, l.Reason }).ToListAsync(ct);
        var openingQty = saved.Where(l => l.Reason.StartsWith(ReasonPrefix)).Sum(l => l.QuantityChange);
        if (saved.Any(l => !l.Reason.StartsWith(ReasonPrefix)) || (stock?.QuantityOnHand ?? 0m) != openingQty)
            return "This item got other stock movements while the import was running (for example a sale or a receipt). Preview the file again.";

        decimal before;
        if (stock is null)
        {
            before = 0m;
            stock = new InventoryStock
            {
                TenantId = tenantId, ProductVariantId = target.VariantId, QuantityOnHand = qty, AverageCost = cost,
                TotalCostValue = qty * cost, LastUpdatedAt = now, CreatedAt = now,
            };
            db.InventoryStocks.Add(stock);
        }
        else
        {
            // Only openings of this import are saved for the item (checked in the plan), so the cost is known.
            before = stock.QuantityOnHand;
            var newQty = before + qty;
            var oldValue = before > 0m ? before * (stock.AverageCost ?? 0m) : 0m;
            var newValue = oldValue + qty * cost;
            stock.QuantityOnHand = newQty;
            stock.AverageCost = newQty > 0m ? newValue / newQty : cost;
            stock.TotalCostValue = newValue;
            stock.LastUpdatedAt = now;
            stock.UpdatedAt = now;
        }

        var asOf = r.AsOfDate!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var reference = OpeningRules.Clean(r.Reference);
        var ledger = new InventoryLedger
        {
            TenantId = tenantId, ProductVariantId = target.VariantId, MovementType = MovementType.StockEntry, ReferenceId = Guid.NewGuid(),
            QuantityBefore = before, QuantityChange = qty, QuantityAfter = before + qty, UnitCost = cost, CostDelta = decimal.Round(qty * cost, 2),
            Reason = OpeningRules.Trim($"{ReasonPrefix} as of {asOf} at {target.PlaceLabel}{(reference is null ? "" : $" | Ref: {reference}")} | {reason}", 500),
            CreatedByUserId = userId, OccurredAt = now, CreatedAt = now,
        };
        db.InventoryLedger.Add(ledger);

        var places = target.Place is null ? new Dictionary<Guid, StockPlace>() : new Dictionary<Guid, StockPlace> { [ledger.Id] = target.Place };
        try
        {
            await StockPlacementService.WithPlacesAsync(places, () => db.SaveChangesAsync(ct));
        }
        catch (DbUpdateException)
        {
            // W6-C03: the item's stock row was created by another posting at the same moment (unique per item).
            return "This item got other stock movements while the import was running (for example a sale or a receipt). Preview the file again.";
        }
        return null;
    }
}
