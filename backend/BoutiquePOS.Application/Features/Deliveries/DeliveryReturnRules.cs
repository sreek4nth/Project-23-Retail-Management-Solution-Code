using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Inventory;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Deliveries;

/// <summary>
/// W4 slice 7 (NR-10, NR-14, OPS-08; check W4-06): returns of a bill that has cross-shop deliveries.
///   - Goods still waiting on a PENDING delivery were never given to the customer, so they cannot be returned
///     (cancel or deliver the delivery first). This keeps stock from being added back twice.
///   - A return may name the delivery it belongs to; then each line may not be more than that delivery gave out,
///     less what was already returned against it.
///   - A return may put the goods back at a chosen shop or godown (by default the delivery's supplying place,
///     else the shop of the return, as before). The place must be of the same legal entity as the bill (between
///     entities: DEC-01), and the user must be able to sell or manage stock there, or be an owner/manager.
/// The refund or credit is still made once, by the shop that made the bill (the normal return flow).
/// </summary>
public static class DeliveryReturnRules
{
    public const string PendingDelivery = "return_pending_delivery";
    public const string DeliveryMismatch = "return_delivery_mismatch";
    public const string PlaceNotAllowed = "return_place_not_allowed";

    public sealed record Resolved(StockPlace? Place, Guid? DeliveryTaskId);

    public static async Task<(Resolved? Value, string? Error, string? Code)> CheckAsync(
        IAppDbContext db, Guid tenantId, ICurrentUserContext user, Guid saleId, Guid? saleShopId,
        IReadOnlyList<(Guid SaleItemId, decimal Quantity)> lines,
        StockLocationKind? placeKind, Guid? placeId, Guid? deliveryTaskId, CancellationToken ct)
    {
        var itemIds = lines.Select(l => l.SaleItemId).Distinct().ToList();

        // 1. Nothing that is still waiting on a pending delivery.
        var sold = await db.SaleItems.AsNoTracking().Where(i => i.TenantId == tenantId && itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Quantity, Name = i.ProductNameSnapshot ?? i.ProductVariant.Product.Name }).ToDictionaryAsync(i => i.Id, ct);
        var pending = await (
            from l in db.DeliveryTaskLines
            join t in db.DeliveryTasks on l.DeliveryTaskId equals t.Id
            where l.TenantId == tenantId && t.SaleId == saleId && t.State == DeliveryTaskState.Pending && itemIds.Contains(l.SaleItemId)
            select new { l.SaleItemId, l.Quantity }).ToListAsync(ct);
        var returnedBefore = await db.SaleReturnItems.AsNoTracking()
            .Where(r => r.TenantId == tenantId && itemIds.Contains(r.OriginalSaleItemId))
            .Select(r => new { r.OriginalSaleItemId, r.ReturnQuantity }).ToListAsync(ct);
        foreach (var g in lines.GroupBy(l => l.SaleItemId))
        {
            if (!sold.TryGetValue(g.Key, out var item)) continue;   // the return quote reports unknown lines
            var waiting = pending.Where(p => p.SaleItemId == g.Key).Sum(p => p.Quantity);
            if (waiting <= 0m) continue;
            var free = item.Quantity - waiting - returnedBefore.Where(r => r.OriginalSaleItemId == g.Key).Sum(r => r.ReturnQuantity);
            if (g.Sum(x => x.Quantity) > free)
                return (null, $"{item.Name}: {waiting:0.###} is still waiting for delivery from another shop, so at most {Math.Max(0m, free):0.###} can be returned. Cancel or deliver that delivery first.", PendingDelivery);
        }

        // 2. The delivery the return belongs to.
        DeliveryTask? task = null;
        if (deliveryTaskId is Guid tid)
        {
            task = await db.DeliveryTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tid && t.TenantId == tenantId, ct);
            if (task is null || task.SaleId != saleId || task.State != DeliveryTaskState.Delivered)
                return (null, "That delivery is not a delivered delivery of this bill.", DeliveryMismatch);
            var given = await db.DeliveryTaskLines.AsNoTracking().Where(l => l.DeliveryTaskId == tid)
                .Select(l => new { l.SaleItemId, l.Quantity }).ToListAsync(ct);
            var backAgainstTask = await (
                from ri in db.SaleReturnItems
                join r in db.SaleReturns on ri.SaleReturnId equals r.Id
                where ri.TenantId == tenantId && r.DeliveryTaskId == tid
                select new { ri.OriginalSaleItemId, ri.ReturnQuantity }).ToListAsync(ct);
            foreach (var g in lines.GroupBy(l => l.SaleItemId))
            {
                var out_ = given.Where(x => x.SaleItemId == g.Key).Sum(x => x.Quantity);
                var left = out_ - backAgainstTask.Where(x => x.OriginalSaleItemId == g.Key).Sum(x => x.ReturnQuantity);
                if (g.Sum(x => x.Quantity) > left)
                    return (null, $"{sold.GetValueOrDefault(g.Key)?.Name ?? "An item"}: only {Math.Max(0m, left):0.###} from delivery {task.TaskNumber} can still be returned.", DeliveryMismatch);
            }
        }

        // 3. Where the goods go back.
        StockPlace? place = null;
        if (placeId is Guid pid)
        {
            place = await StockPlacementService.FindPlaceAsync(db, tenantId, placeKind ?? StockLocationKind.Shop, pid, ct);
            if (place is null) return (null, "The shop or godown for the returned goods was not found or is not active.", PlaceNotAllowed);
        }
        else if (task is not null)
        {
            place = await StockPlacementService.FindPlaceAsync(db, tenantId, task.SupplyingKind, task.SupplyingLocationId, ct);
        }

        if (place is not null && saleShopId is Guid billShop && place.ShopId != billShop)
        {
            var entities = await db.Shops.AsNoTracking().Where(s => s.Id == billShop || s.Id == place.ShopId)
                .Select(s => new { s.Id, s.LegalEntityId }).ToListAsync(ct);
            if (entities.Select(e => e.LegalEntityId).Distinct().Count() != 1)
                return (null, "The goods cannot go back to a shop of another legal entity until the customer's decision DEC-01 is approved.", DeliveryErrors.CrossEntity);
            if (!RoleNames.IsManagerOrAbove(user.Role) && !await DeliveryAccess.CanDeliverAsync(db, tenantId, user, place.ShopId, ct))
                return (null, "You cannot put goods back at that shop. Ask an owner or manager.", PlaceNotAllowed);
        }
        return (new Resolved(place, task?.Id), null, null);
    }
}
