using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Inventory;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.StockPlaces;

// W2 slice 8c (NR-14, NR-15; check W2-03): stock count with manager approval, and minimum stock
// per place with a manual reorder list.
//   - Count: ManageStock in the place's shop; the quantity at the place is noted when submitted;
//     nothing changes until a decision.
//   - Approve / reject: owner or manager with ManageStock there. A manager cannot approve a count
//     they made (owner may). Approval adjusts stock by (counted - noted quantity) per line, with
//     the stock-adjustment cost rules (gain at the average cost with a cost layer, loss at the
//     average cost); sales made after the count are kept. The adjustment is placed at the
//     counted place. A count is decided once (row lock); an approval that would take the whole
//     business below zero is refused (count again).
public static class StockCountErrors
{
    public const string NotFound = "count_not_found";
    public const string Invalid = "count_invalid";
    public const string Decided = "count_already_decided";
    public const string SelfApproval = "count_self_approval";
    public const string Negative = "count_negative_stock";
}

public class StockCountLineInput
{
    public Guid ProductVariantId { get; set; }
    public decimal CountedQuantity { get; set; }
}

public class SubmitStockCount_Command : IRequest<Result<StockCount_Response>>
{
    public StockLocationKind Kind { get; set; }
    public Guid LocationId { get; set; }
    public string? Note { get; set; }
    public List<StockCountLineInput> Lines { get; set; } = new();
}

public class DecideStockCount_Command : IRequest<Result<StockCount_Response>>
{
    public Guid StockCountId { get; set; }
    public bool Approve { get; set; }
    public string? Note { get; set; }
}

public class StockCountLineResponse
{
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal SystemQuantity { get; set; }
    public decimal CountedQuantity { get; set; }
    public decimal Difference { get; set; }
}

public class StockCount_Response
{
    public Guid StockCountId { get; set; }
    public string CountNumber { get; set; } = string.Empty;
    public StockLocationKind Kind { get; set; }
    public Guid LocationId { get; set; }
    public string PlaceLabel { get; set; } = string.Empty;
    public StockCountStatus Status { get; set; }
    public string? Note { get; set; }
    public Guid CountedByUserId { get; set; }
    public string? CountedByName { get; set; }
    public DateTime SubmittedAt { get; set; }
    public string? DecidedByName { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public List<StockCountLineResponse> Lines { get; set; } = new();
}

internal static class StockCountRead
{
    public static async Task<StockCount_Response> ToResponseAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user, StockCount c, CancellationToken ct)
    {
        var places = await StockPlaceLookup.VisibleAsync(db, tenantId, user, ct);
        var ids = new[] { c.CountedByUserId, c.DecidedByUserId ?? Guid.Empty };
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return new StockCount_Response
        {
            StockCountId = c.Id,
            CountNumber = c.CountNumber,
            Kind = c.LocationKind,
            LocationId = c.LocationId,
            PlaceLabel = StockPlaceLookup.LabelOf(places, c.LocationKind, c.LocationId),
            Status = c.Status,
            Note = c.Note,
            CountedByUserId = c.CountedByUserId,
            CountedByName = names.GetValueOrDefault(c.CountedByUserId),
            SubmittedAt = c.SubmittedAt,
            DecidedByName = c.DecidedByUserId is Guid d ? names.GetValueOrDefault(d) : null,
            DecidedAt = c.DecidedAt,
            DecisionNote = c.DecisionNote,
            Lines = c.Lines.OrderBy(l => l.LineNumber).Select(l => new StockCountLineResponse
            {
                LineNumber = l.LineNumber, ProductVariantId = l.ProductVariantId, ProductName = l.ProductName, Sku = l.Sku,
                SystemQuantity = l.SystemQuantity, CountedQuantity = l.CountedQuantity, Difference = l.Difference,
            }).ToList(),
        };
    }

    public static string? Clean(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length <= max ? value.Trim() : value.Trim()[..max];
}

public class SubmitStockCount_Handler : IRequestHandler<SubmitStockCount_Command, Result<StockCount_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public SubmitStockCount_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<StockCount_Response>> Handle(SubmitStockCount_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<StockCount_Response> Fail(string m, string c) => Result<StockCount_Response>.Failure(m, c);

        if (request.Lines.Count == 0)
            return Fail("Add at least one counted item.", StockCountErrors.Invalid);
        if (request.Lines.Any(l => l.CountedQuantity < 0m || decimal.Round(l.CountedQuantity, 3) != l.CountedQuantity))
            return Fail("Counted quantities must be zero or more, with at most 3 decimals.", StockCountErrors.Invalid);
        if (request.Lines.Select(l => l.ProductVariantId).Distinct().Count() != request.Lines.Count)
            return Fail("An item can be on the count only once.", StockCountErrors.Invalid);

        var defaultPlace = await StockPlacementService.DefaultPlaceAsync(_db, tenantId, ct);
        if (defaultPlace is null)
            return Fail("Set up a shop before counting stock by place.", StockPlaceErrors.NoShops);
        var place = await StockPlacementService.FindPlaceAsync(_db, tenantId, request.Kind, request.LocationId, ct);
        if (place is null)
            return Fail("Shop or godown not found or not active.", StockPlaceErrors.PlaceNotFound);
        if (!await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, place.ShopId, ShopCapability.ManageStock, ct))
            return Fail("You do not have stock permission (ManageStock) for this shop.", StockPlaceErrors.Forbidden);

        var ids = request.Lines.Select(l => l.ProductVariantId).ToList();
        var variants = await _db.ProductVariants.AsNoTracking()
            .Where(v => v.TenantId == tenantId && ids.Contains(v.Id) && v.IsActive)
            .Select(v => new { v.Id, v.Sku, Name = v.Product.Name })
            .ToDictionaryAsync(v => v.Id, ct);
        if (variants.Count != ids.Count)
            return Fail("One of the items was not found or is not active.", StockCountErrors.Invalid);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var now = DateTime.UtcNow;
        var count = new StockCount
        {
            TenantId = tenantId,
            CountNumber = await DocumentNumbers.NextAsync(_db, tenantId, "CNT", ct),
            LocationKind = place.Kind, LocationId = place.LocationId, ShopId = place.ShopId,
            Status = StockCountStatus.Submitted,
            Note = StockCountRead.Clean(request.Note, 500),
            CountedByUserId = _user.UserId,
            SubmittedAt = now,
        };
        _db.StockCounts.Add(count);

        var number = 0;
        foreach (var line in request.Lines)
        {
            var v = variants[line.ProductVariantId];
            await StockPlacementService.EnsurePlacedAsync(_db, tenantId, v.Id, defaultPlace,
                await StockPlacementService.CompanyQuantityAsync(_db, tenantId, v.Id, ct), _user.UserId, ct);
            var system = await _db.LocationStocks.AsNoTracking()
                .Where(l => l.TenantId == tenantId && l.ProductVariantId == v.Id && l.LocationKind == place.Kind && l.LocationId == place.LocationId)
                .Select(l => (decimal?)l.QuantityOnHand).FirstOrDefaultAsync(ct) ?? 0m;
            var countLine = new StockCountLine
            {
                TenantId = tenantId, StockCountId = count.Id, LineNumber = ++number,
                ProductVariantId = v.Id, ProductName = v.Name, Sku = v.Sku,
                SystemQuantity = system, CountedQuantity = line.CountedQuantity, Difference = line.CountedQuantity - system,
            };
            _db.StockCountLines.Add(countLine);
            if (!count.Lines.Contains(countLine))
                count.Lines.Add(countLine);
        }

        await _db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return Result<StockCount_Response>.Success(await StockCountRead.ToResponseAsync(_db, tenantId, _user, count, ct));
    }
}

public class DecideStockCount_Handler : IRequestHandler<DecideStockCount_Command, Result<StockCount_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public DecideStockCount_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<StockCount_Response>> Handle(DecideStockCount_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<StockCount_Response> Fail(string m, string c) => Result<StockCount_Response>.Failure(m, c);

        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Fail("Only an owner or manager can approve or reject a count.", StockPlaceErrors.Forbidden);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;

        // One decision per count: the count row is locked and its status checked under the lock.
        var count = (await _db.StockCounts
                .FromSqlInterpolated($@"SELECT * FROM stock_counts WHERE ""Id"" = {request.StockCountId} AND ""TenantId"" = {tenantId} FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct))
            .FirstOrDefault();
        if (count is null || !await ShopScopeService.CanViewRecordAsync(_db, tenantId, _user.UserId, _user.Role, count.ShopId, ct))
            return Fail("Stock count not found.", StockCountErrors.NotFound);
        if (count.Status != StockCountStatus.Submitted)
            return Fail($"{count.CountNumber} was already {count.Status.ToString().ToLowerInvariant()}.", StockCountErrors.Decided);
        if (!await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, count.ShopId, ShopCapability.ManageStock, ct))
            return Fail("You do not have stock permission (ManageStock) for this shop.", StockPlaceErrors.Forbidden);
        if (request.Approve && count.CountedByUserId == _user.UserId && !ShopScopeService.IsGroupWideRole(_user.Role))
            return Fail("Another manager or the owner must approve a count you made.", StockCountErrors.SelfApproval);

        var lines = await _db.StockCountLines.Where(l => l.TenantId == tenantId && l.StockCountId == count.Id)
            .OrderBy(l => l.LineNumber).ToListAsync(ct);
        var now = DateTime.UtcNow;
        count.DecidedByUserId = _user.UserId;
        count.DecidedAt = now;
        count.DecisionNote = StockCountRead.Clean(request.Note, 500);
        count.UpdatedAt = now;

        if (!request.Approve)
        {
            count.Status = StockCountStatus.Rejected;
        }
        else
        {
            var changing = lines.Where(l => l.Difference != 0m).OrderBy(l => l.ProductVariantId).ToList();
            var variantIds = changing.Select(l => l.ProductVariantId).ToArray();
            var stocks = variantIds.Length == 0 ? new List<InventoryStock>() : await _db.InventoryStocks
                .FromSqlInterpolated($@"SELECT * FROM inventory_stocks WHERE ""TenantId"" = {tenantId} AND ""ProductVariantId"" = ANY({variantIds}) ORDER BY ""ProductVariantId"" FOR UPDATE")
                .IgnoreQueryFilters()
                .ToListAsync(ct);
            var placeLabel = StockPlaceLookup.LabelOf(await StockPlaceLookup.VisibleAsync(_db, tenantId, _user, ct), count.LocationKind, count.LocationId);
            var costPrices = await _db.ProductVariants.AsNoTracking().Where(v => variantIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.CostPrice, ct);

            foreach (var line in changing)
            {
                var stock = stocks.FirstOrDefault(s => s.ProductVariantId == line.ProductVariantId);
                var before = stock?.QuantityOnHand ?? 0m;
                if (before + line.Difference < 0m)
                    return Fail($"{line.ProductName} ({line.Sku}): approving would take the business stock below zero. Count again.", StockCountErrors.Negative);

                decimal? unitCost;
                if (line.Difference > 0m)
                {
                    // Gain: valued at the current average cost (else the item's cost price), with a cost layer.
                    var cost = stock?.AverageCost ?? costPrices.GetValueOrDefault(line.ProductVariantId);
                    unitCost = cost;
                    if (stock is null)
                    {
                        stock = new InventoryStock
                        {
                            TenantId = tenantId, ProductVariantId = line.ProductVariantId, QuantityOnHand = line.Difference,
                            AverageCost = cost, TotalCostValue = line.Difference * cost, LastUpdatedAt = now,
                        };
                        _db.InventoryStocks.Add(stock);
                    }
                    else
                    {
                        var oldAvg = stock.AverageCost ?? 0m;
                        var newQty = stock.QuantityOnHand + line.Difference;
                        var newValue = stock.QuantityOnHand * oldAvg + line.Difference * cost;
                        stock.AverageCost = newQty > 0m ? newValue / newQty : 0m;
                        stock.TotalCostValue = newValue;
                        stock.QuantityOnHand = newQty;
                        stock.LastUpdatedAt = now;
                        stock.UpdatedAt = now;
                    }
                    _db.StockCostLayers.Add(new StockCostLayer
                    {
                        TenantId = tenantId, ProductVariantId = line.ProductVariantId, RemainingQuantity = line.Difference,
                        UnitCost = cost, ReceivedAt = now, ReferenceType = CostLayerReferenceType.Adjustment, ReferenceId = line.Id,
                        IsEstimated = cost == 0m,
                        EstimatedReason = cost == 0m ? "Stock count gain with no known cost." : null,
                        CreatedAt = now,
                    });
                }
                else
                {
                    // Loss: valued at the current average cost (as a stock adjustment).
                    unitCost = stock!.AverageCost is > 0m ? stock.AverageCost : null;
                    stock.QuantityOnHand += line.Difference;
                    if (stock.AverageCost.HasValue)
                        stock.TotalCostValue = stock.AverageCost.Value * stock.QuantityOnHand;
                    stock.LastUpdatedAt = now;
                    stock.UpdatedAt = now;
                }

                _db.InventoryLedger.Add(new InventoryLedger
                {
                    TenantId = tenantId,
                    ProductVariantId = line.ProductVariantId,
                    MovementType = MovementType.Adjustment,
                    ReferenceId = line.Id,   // the count line: placed at the counted place
                    QuantityBefore = before,
                    QuantityChange = line.Difference,
                    QuantityAfter = before + line.Difference,
                    UnitCost = unitCost,
                    CostDelta = unitCost.HasValue ? line.Difference * unitCost.Value : null,
                    Reason = $"Stock count {count.CountNumber} at {placeLabel}",
                    CreatedByUserId = _user.UserId,
                    OccurredAt = now,
                });
            }
            count.Status = StockCountStatus.Approved;
        }

        await _db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        count.Lines = lines;
        return Result<StockCount_Response>.Success(await StockCountRead.ToResponseAsync(_db, tenantId, _user, count, ct));
    }
}

public class ListStockCounts_Query : IRequest<Result<ListStockCounts_Response>>
{
    public StockCountStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public class ListStockCounts_Response
{
    public List<StockCount_Response> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class ListStockCounts_Handler : IRequestHandler<ListStockCounts_Query, Result<ListStockCounts_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public ListStockCounts_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<ListStockCounts_Response>> Handle(ListStockCounts_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var query = _db.StockCounts.AsNoTracking().Where(c => c.TenantId == tenantId);
        if (request.Status is StockCountStatus status) query = query.Where(c => c.Status == status);
        var visible = await ShopScopeService.VisibleShopIdsAsync(_db, tenantId, _user.UserId, _user.Role, ct);
        if (visible is not null)
        {
            var ids = visible.ToList();
            query = query.Where(c => ids.Contains(c.ShopId));
        }
        var total = await query.CountAsync(ct);
        var counts = await query.OrderByDescending(c => c.SubmittedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Include(c => c.Lines).ToListAsync(ct);
        var items = new List<StockCount_Response>();
        foreach (var c in counts)
            items.Add(await StockCountRead.ToResponseAsync(_db, tenantId, _user, c, ct));
        return Result<ListStockCounts_Response>.Success(new ListStockCounts_Response { Items = items, TotalCount = total, Page = page, PageSize = pageSize });
    }
}

// ---- Minimum stock per place (NR-15) ------------------------------------------------------

public class SetPlaceMinimum_Command : IRequest<Result<bool>>
{
    public StockLocationKind Kind { get; set; }
    public Guid LocationId { get; set; }
    public Guid ProductVariantId { get; set; }
    public decimal MinimumQuantity { get; set; }   // 0 removes the minimum
}

public class SetPlaceMinimum_Handler : IRequestHandler<SetPlaceMinimum_Command, Result<bool>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public SetPlaceMinimum_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<bool>> Handle(SetPlaceMinimum_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (request.MinimumQuantity < 0m || decimal.Round(request.MinimumQuantity, 3) != request.MinimumQuantity)
            return Result<bool>.Failure("Minimum must be zero or more, with at most 3 decimals.", StockCountErrors.Invalid);
        var place = await StockPlacementService.FindPlaceAsync(_db, tenantId, request.Kind, request.LocationId, ct);
        if (place is null)
            return Result<bool>.Failure("Shop or godown not found or not active.", StockPlaceErrors.PlaceNotFound);
        if (!await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, place.ShopId, ShopCapability.ManageStock, ct))
            return Result<bool>.Failure("You do not have stock permission (ManageStock) for this shop.", StockPlaceErrors.Forbidden);
        if (!await _db.ProductVariants.AnyAsync(v => v.TenantId == tenantId && v.Id == request.ProductVariantId, ct))
            return Result<bool>.Failure("Item not found.", StockCountErrors.Invalid);

        var row = await _db.PlaceMinimumStocks.FirstOrDefaultAsync(m => m.TenantId == tenantId && m.ProductVariantId == request.ProductVariantId
            && m.LocationKind == place.Kind && m.LocationId == place.LocationId, ct);
        if (request.MinimumQuantity == 0m)
        {
            if (row is not null) _db.PlaceMinimumStocks.Remove(row);
        }
        else if (row is null)
        {
            _db.PlaceMinimumStocks.Add(new PlaceMinimumStock
            {
                TenantId = tenantId, ProductVariantId = request.ProductVariantId, LocationKind = place.Kind, LocationId = place.LocationId,
                ShopId = place.ShopId, MinimumQuantity = request.MinimumQuantity, UpdatedByUserId = _user.UserId,
            });
        }
        else
        {
            row.MinimumQuantity = request.MinimumQuantity;
            row.UpdatedByUserId = _user.UserId;
            row.UpdatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }
}

public class GetPlaceMinimums_Query : IRequest<Result<List<PlaceMinimumRow>>>
{
    public StockLocationKind Kind { get; set; }
    public Guid LocationId { get; set; }
    public bool BelowOnly { get; set; }
}

public class PlaceMinimumRow
{
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal MinimumQuantity { get; set; }
    public decimal QuantityHere { get; set; }
    public decimal ShortBy { get; set; }   // to reorder or move here (0 when at or above the minimum)
}

public class GetPlaceMinimums_Handler : IRequestHandler<GetPlaceMinimums_Query, Result<List<PlaceMinimumRow>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetPlaceMinimums_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<List<PlaceMinimumRow>>> Handle(GetPlaceMinimums_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var places = await StockPlaceLookup.VisibleAsync(_db, tenantId, _user, ct);
        var place = places.FirstOrDefault(p => p.Kind == request.Kind && p.LocationId == request.LocationId);
        if (place is null)
            return Result<List<PlaceMinimumRow>>.Failure("Shop or godown not found.", StockPlaceErrors.PlaceNotFound);

        var mins = await _db.PlaceMinimumStocks.AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.LocationKind == place.Kind && m.LocationId == place.LocationId)
            .Join(_db.ProductVariants, m => m.ProductVariantId, v => v.Id, (m, v) => new { m.ProductVariantId, m.MinimumQuantity, v.Sku, Name = v.Product.Name })
            .ToListAsync(ct);
        var ids = mins.Select(m => m.ProductVariantId).ToList();
        var placed = await _db.LocationStocks.AsNoTracking().Where(l => l.TenantId == tenantId && ids.Contains(l.ProductVariantId))
            .Select(l => new { l.ProductVariantId, l.LocationKind, l.LocationId, l.QuantityOnHand }).ToListAsync(ct);
        var company = await _db.InventoryStocks.AsNoTracking().Where(i => i.TenantId == tenantId && ids.Contains(i.ProductVariantId))
            .ToDictionaryAsync(i => i.ProductVariantId, i => i.QuantityOnHand, ct);

        var rows = mins.Select(m =>
        {
            var mine = placed.Where(p => p.ProductVariantId == m.ProductVariantId).ToList();
            var here = mine.FirstOrDefault(p => p.LocationKind == place.Kind && p.LocationId == place.LocationId)?.QuantityOnHand
                       ?? (mine.Count == 0 && place.IsDefault ? company.GetValueOrDefault(m.ProductVariantId) : 0m);
            return new PlaceMinimumRow
            {
                ProductVariantId = m.ProductVariantId, ProductName = m.Name, Sku = m.Sku, MinimumQuantity = m.MinimumQuantity,
                QuantityHere = here, ShortBy = Math.Max(0m, m.MinimumQuantity - here),
            };
        })
        .Where(r => !request.BelowOnly || r.ShortBy > 0m)
        .OrderByDescending(r => r.ShortBy).ThenBy(r => r.ProductName)
        .ToList();
        return Result<List<PlaceMinimumRow>>.Success(rows);
    }
}
