using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Inventory;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.StockPlaces;

// W2 slice 8a/8b (NR-14; check W2-03): stock by place (shops and godowns) and stock transfers.

public static class StockPlaceErrors
{
    public const string NoShops = "no_shops";
    public const string PlaceNotFound = "place_not_found";
    public const string Invalid = "transfer_invalid";
    public const string Forbidden = "stock_forbidden";
    public const string NotEnough = "insufficient_place_stock";
    public const string KeyConflict = "operation_key_conflict";
    public const string NotFound = "transfer_not_found";
    public const string CrossEntity = "transfer_cross_entity";   // GAP-W7-004
}

public class StockPlaceItem
{
    public StockLocationKind Kind { get; set; }
    public Guid LocationId { get; set; }
    public Guid ShopId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
}

internal static class StockPlaceLookup
{
    // Active shops and godowns of the shops this user can see, default place first.
    public static async Task<List<StockPlaceItem>> VisibleAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user, CancellationToken ct)
    {
        var visible = await ShopScopeService.VisibleShopIdsAsync(db, tenantId, user.UserId, user.Role, ct);
        var shops = await db.Shops.AsNoTracking().Where(s => s.TenantId == tenantId && s.IsActive)
            .OrderBy(s => s.Code).ThenBy(s => s.Id).ToListAsync(ct);
        var godowns = await db.Godowns.AsNoTracking().Where(g => g.TenantId == tenantId && g.IsActive)
            .OrderBy(g => g.Code).ToListAsync(ct);
        var defaultShop = shops.FirstOrDefault()?.Id;
        var list = new List<StockPlaceItem>();
        foreach (var s in shops.Where(s => visible is null || visible.Contains(s.Id)))
        {
            list.Add(new StockPlaceItem
            {
                Kind = StockLocationKind.Shop, LocationId = s.Id, ShopId = s.Id, Code = s.Code, Name = s.Name,
                Label = $"{s.Code} – {s.Name}", IsDefault = s.Id == defaultShop,
            });
            foreach (var g in godowns.Where(g => g.ShopId == s.Id))
                list.Add(new StockPlaceItem
                {
                    Kind = StockLocationKind.Godown, LocationId = g.Id, ShopId = s.Id, Code = g.Code, Name = g.Name,
                    Label = $"{g.Code} – {g.Name} (godown of {s.Code})",
                });
        }
        return list;
    }

    public static string LabelOf(List<StockPlaceItem> places, StockLocationKind kind, Guid id) =>
        places.FirstOrDefault(p => p.Kind == kind && p.LocationId == id)?.Label ?? (kind == StockLocationKind.Shop ? "Shop" : "Godown");
}

// ---- Places ----------------------------------------------------------------------------

public class ListStockPlaces_Query : IRequest<Result<List<StockPlaceItem>>> { }

public class ListStockPlaces_Handler : IRequestHandler<ListStockPlaces_Query, Result<List<StockPlaceItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public ListStockPlaces_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<List<StockPlaceItem>>> Handle(ListStockPlaces_Query request, CancellationToken ct) =>
        Result<List<StockPlaceItem>>.Success(await StockPlaceLookup.VisibleAsync(_db, _tenant.TenantId, _user, ct));
}

// ---- Stock at a place --------------------------------------------------------------------

public class GetStockAtPlace_Query : IRequest<Result<StockAtPlace_Response>>
{
    public StockLocationKind Kind { get; set; }
    public Guid LocationId { get; set; }
    public string? Search { get; set; }
    // ENH-31b: filter by category and brand on the server (the list is paged). NoBrand = products without a brand.
    public Guid? CategoryId { get; set; }
    public Guid? BrandId { get; set; }
    public bool NoBrand { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public class StockAtPlaceRow
{
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string? BrandName { get; set; }
    public decimal QuantityHere { get; set; }
    public decimal CompanyQuantity { get; set; }
}

public class StockFilterOption
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class StockAtPlace_Response
{
    public StockPlaceItem Place { get; set; } = new();
    public List<StockAtPlaceRow> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    // ENH-31b: the categories and brands of active items, for the filter lists (not only the ones on this page).
    public List<StockFilterOption> Categories { get; set; } = new();
    public List<StockFilterOption> Brands { get; set; } = new();
    public bool HasItemsWithoutBrand { get; set; }
}

public class GetStockAtPlace_Handler : IRequestHandler<GetStockAtPlace_Query, Result<StockAtPlace_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetStockAtPlace_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<StockAtPlace_Response>> Handle(GetStockAtPlace_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var places = await StockPlaceLookup.VisibleAsync(_db, tenantId, _user, ct);
        var place = places.FirstOrDefault(p => p.Kind == request.Kind && p.LocationId == request.LocationId);
        if (place is null)
            return Result<StockAtPlace_Response>.Failure("Shop or godown not found.", StockPlaceErrors.PlaceNotFound);

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);
        var variants = _db.ProductVariants.AsNoTracking().Where(v => v.TenantId == tenantId && v.IsActive);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            variants = variants.Where(v => v.Sku.ToLower().Contains(s) || v.Product.Name.ToLower().Contains(s));
        }

        // ENH-31b: the filter lists come from all active items, before the category and brand filter.
        var active = _db.ProductVariants.AsNoTracking().Where(v => v.TenantId == tenantId && v.IsActive);
        var categories = (await active.Select(v => new { Id = v.Product.CategoryId, v.Product.Category.Name }).Distinct().ToListAsync(ct))
            .OrderBy(o => o.Name).Select(o => new StockFilterOption { Id = o.Id, Name = o.Name }).ToList();
        var brands = (await active.Where(v => v.Product.BrandId != null)
                .Select(v => new { Id = v.Product.BrandId!.Value, v.Product.Brand!.Name }).Distinct().ToListAsync(ct))
            .OrderBy(o => o.Name).Select(o => new StockFilterOption { Id = o.Id, Name = o.Name }).ToList();
        var hasNoBrand = await active.AnyAsync(v => v.Product.BrandId == null, ct);

        if (request.CategoryId.HasValue)
            variants = variants.Where(v => v.Product.CategoryId == request.CategoryId.Value);
        if (request.NoBrand)
            variants = variants.Where(v => v.Product.BrandId == null);
        else if (request.BrandId.HasValue)
            variants = variants.Where(v => v.Product.BrandId == request.BrandId.Value);

        var total = await variants.CountAsync(ct);
        var rows = await variants.OrderBy(v => v.Product.Name).ThenBy(v => v.Sku)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(v => new StockAtPlaceRow
            {
                ProductVariantId = v.Id,
                ProductName = v.Product.Name,
                Sku = v.Sku,
                CategoryName = v.Product.Category.Name,
                BrandName = v.Product.Brand != null ? v.Product.Brand.Name : null,
                CompanyQuantity = _db.InventoryStocks.Where(i => i.TenantId == tenantId && i.ProductVariantId == v.Id)
                    .Select(i => (decimal?)i.QuantityOnHand).FirstOrDefault() ?? 0m,
            })
            .ToListAsync(ct);

        var ids = rows.Select(r => r.ProductVariantId).ToList();
        var placed = await _db.LocationStocks.AsNoTracking()
            .Where(l => l.TenantId == tenantId && ids.Contains(l.ProductVariantId))
            .Select(l => new { l.ProductVariantId, l.LocationKind, l.LocationId, l.QuantityOnHand })
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            var mine = placed.Where(p => p.ProductVariantId == row.ProductVariantId).ToList();
            var here = mine.FirstOrDefault(p => p.LocationKind == place.Kind && p.LocationId == place.LocationId);
            // Not placed yet: all of the item's stock is at the default place.
            row.QuantityHere = here?.QuantityOnHand ?? (mine.Count == 0 && place.IsDefault ? row.CompanyQuantity : 0m);
        }

        return Result<StockAtPlace_Response>.Success(new StockAtPlace_Response
        {
            Place = place, Items = rows, TotalCount = total, Page = page, PageSize = pageSize,
            Categories = categories, Brands = brands, HasItemsWithoutBrand = hasNoBrand,
        });
    }
}

// ---- Transfers ---------------------------------------------------------------------------

public class StockTransferLineInput
{
    public Guid ProductVariantId { get; set; }
    public decimal Quantity { get; set; }
}

public class PostStockTransfer_Command : IRequest<Result<StockTransfer_Response>>
{
    public string? OperationKey { get; set; }   // from the Idempotency-Key header
    public StockLocationKind FromKind { get; set; }
    public Guid FromLocationId { get; set; }
    public StockLocationKind ToKind { get; set; }
    public Guid ToLocationId { get; set; }
    public string? Note { get; set; }
    public List<StockTransferLineInput> Lines { get; set; } = new();
}

public class StockTransferLineResponse
{
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
}

public class StockTransfer_Response
{
    public Guid StockTransferId { get; set; }
    public string TransferNumber { get; set; } = string.Empty;
    public StockLocationKind FromKind { get; set; }
    public Guid FromLocationId { get; set; }
    public string FromLabel { get; set; } = string.Empty;
    public StockLocationKind ToKind { get; set; }
    public Guid ToLocationId { get; set; }
    public string ToLabel { get; set; } = string.Empty;
    public string? Note { get; set; }
    public string? CreatedByName { get; set; }
    public DateTime PostedAt { get; set; }
    public List<StockTransferLineResponse> Lines { get; set; } = new();
    public bool IsReplay { get; set; }
}

public class PostStockTransfer_Handler : IRequestHandler<PostStockTransfer_Command, Result<StockTransfer_Response>>
{
    public const string OperationTypeName = "StockTransfer";

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public PostStockTransfer_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<StockTransfer_Response>> Handle(PostStockTransfer_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<StockTransfer_Response> Fail(string message, string code) => Result<StockTransfer_Response>.Failure(message, code);

        var key = request.OperationKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 64)
            return Fail("An Idempotency-Key header (up to 64 characters) is required.", StockPlaceErrors.Invalid);
        if (request.Lines.Count == 0)
            return Fail("Add at least one item.", StockPlaceErrors.Invalid);
        if (request.Lines.Any(l => l.Quantity <= 0m || decimal.Round(l.Quantity, 3) != l.Quantity))
            return Fail("Each quantity must be more than zero, with at most 3 decimals.", StockPlaceErrors.Invalid);
        if (request.Lines.Select(l => l.ProductVariantId).Distinct().Count() != request.Lines.Count)
            return Fail("An item can be on the transfer only once.", StockPlaceErrors.Invalid);
        if (request.FromKind == request.ToKind && request.FromLocationId == request.ToLocationId)
            return Fail("Choose two different places.", StockPlaceErrors.Invalid);

        var defaultPlace = await StockPlacementService.DefaultPlaceAsync(_db, tenantId, ct);
        if (defaultPlace is null)
            return Fail("Set up a shop before moving stock.", StockPlaceErrors.NoShops);
        var from = await StockPlacementService.FindPlaceAsync(_db, tenantId, request.FromKind, request.FromLocationId, ct);
        var to = await StockPlacementService.FindPlaceAsync(_db, tenantId, request.ToKind, request.ToLocationId, ct);
        if (from is null || to is null)
            return Fail("Shop or godown not found or not active.", StockPlaceErrors.PlaceNotFound);

        // ManageStock is needed in the shop that owns each place (owner: all shops).
        foreach (var shopId in new[] { from.ShopId, to.ShopId }.Distinct())
            if (!await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, shopId, ShopCapability.ManageStock, ct))
                return Fail("You do not have stock permission (ManageStock) for this shop.", StockPlaceErrors.Forbidden);

        // GAP-W7-004 (DEC-01): shops of different legal entities have different GSTINs, so stock moved between them
        // is a supply from one business to another. The document and tax for it wait for the customer's CA, so the
        // server refuses such a transfer, before anything is claimed or moved. Shops and godowns of one entity move freely.
        if (from.ShopId != to.ShopId)
        {
            var entityCount = await _db.Shops.AsNoTracking()
                .Where(s => s.TenantId == tenantId && (s.Id == from.ShopId || s.Id == to.ShopId))
                .Select(s => s.LegalEntityId).Distinct().CountAsync(ct);
            if (entityCount > 1)
                return Fail("The two places belong to shops of different legal entities (different GSTINs). Moving stock between entities "
                            + "needs a document between them, which waits for the customer's CA decision (DEC-01), so it cannot be done yet.",
                    StockPlaceErrors.CrossEntity);
        }

        var variantIds = request.Lines.Select(l => l.ProductVariantId).OrderBy(id => id).ToArray();
        var variants = await _db.ProductVariants.AsNoTracking()
            .Where(v => v.TenantId == tenantId && variantIds.Contains(v.Id) && v.IsActive)
            .Select(v => new { v.Id, v.Sku, Name = v.Product.Name })
            .ToDictionaryAsync(v => v.Id, ct);
        if (variants.Count != variantIds.Length)
            return Fail("One of the items was not found or is not active.", StockPlaceErrors.Invalid);

        var fingerprint = Fingerprint(request);
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;

        var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
            VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {key}, {OperationTypeName}, {fingerprint}, {string.Empty})
            ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", ct);
        if (claimed == 0)
        {
            var existing = await _db.PostedOperations.AsNoTracking()
                .Where(o => o.TenantId == tenantId && o.OperationKey == key)
                .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
                .FirstAsync(ct);
            if (existing.OperationType != OperationTypeName || existing.RequestFingerprint != fingerprint)
                return Fail("This Idempotency-Key was already used with a different request.", StockPlaceErrors.KeyConflict);
            var replay = JsonSerializer.Deserialize<StockTransfer_Response>(existing.ResponseJson)
                ?? throw new InvalidOperationException("Stored transfer result could not be read.");
            replay.IsReplay = true;
            return Result<StockTransfer_Response>.Success(replay);
        }

        // Items not placed yet start at the default place with their company quantity.
        foreach (var id in variantIds)
            await StockPlacementService.EnsurePlacedAsync(_db, tenantId, id, defaultPlace,
                await StockPlacementService.CompanyQuantityAsync(_db, tenantId, id, ct), _user.UserId, ct);

        // Lock both places' rows of these items in a fixed order, then check the "from" quantity.
        var fromKind = from.Kind.ToString();
        var toKind = to.Kind.ToString();
        var locked = await _db.LocationStocks
            .FromSqlInterpolated($@"SELECT * FROM location_stocks
                WHERE ""TenantId"" = {tenantId} AND ""ProductVariantId"" = ANY({variantIds})
                  AND ((""LocationKind"" = {fromKind} AND ""LocationId"" = {from.LocationId}) OR (""LocationKind"" = {toKind} AND ""LocationId"" = {to.LocationId}))
                ORDER BY ""ProductVariantId"", ""LocationKind"", ""LocationId"" FOR UPDATE")
            .AsNoTracking().IgnoreQueryFilters()
            .ToListAsync(ct);
        foreach (var line in request.Lines)
        {
            var have = locked.FirstOrDefault(l => l.ProductVariantId == line.ProductVariantId
                && l.LocationKind == from.Kind && l.LocationId == from.LocationId)?.QuantityOnHand ?? 0m;
            if (have < line.Quantity)
                return Fail($"{variants[line.ProductVariantId].Name} ({variants[line.ProductVariantId].Sku}): only {have:0.###} at the place you are moving from.",
                    StockPlaceErrors.NotEnough);
        }

        var now = DateTime.UtcNow;
        var transfer = new StockTransfer
        {
            TenantId = tenantId,
            TransferNumber = await DocumentNumbers.NextAsync(_db, tenantId, "TRF", ct),
            FromKind = from.Kind, FromLocationId = from.LocationId, FromShopId = from.ShopId,
            ToKind = to.Kind, ToLocationId = to.LocationId, ToShopId = to.ShopId,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()[..Math.Min(500, request.Note.Trim().Length)],
            CreatedByUserId = _user.UserId,
            PostedAt = now,
        };
        _db.StockTransfers.Add(transfer);

        var number = 0;
        foreach (var line in request.Lines)
        {
            var v = variants[line.ProductVariantId];
            var transferLine = new StockTransferLine
            {
                TenantId = tenantId, StockTransferId = transfer.Id, LineNumber = ++number,
                ProductVariantId = v.Id, ProductName = v.Name, Sku = v.Sku, Quantity = line.Quantity,
            };
            _db.StockTransferLines.Add(transferLine);

            var fromAfter = await StockPlacementService.AddAsync(_db, tenantId, v.Id, from, -line.Quantity, ct);
            var toAfter = await StockPlacementService.AddAsync(_db, tenantId, v.Id, to, line.Quantity, ct);
            foreach (var (place, change, after) in new[] { (from, -line.Quantity, fromAfter), (to, line.Quantity, toAfter) })
                _db.LocationStockMovements.Add(new LocationStockMovement
                {
                    TenantId = tenantId, ProductVariantId = v.Id, LocationKind = place.Kind, LocationId = place.LocationId,
                    QuantityChange = change, QuantityAfter = after, Source = StockPlacementService.TransferSource,
                    ReferenceId = transfer.Id, StockTransferId = transfer.Id, Note = transfer.TransferNumber,
                    CreatedByUserId = _user.UserId, OccurredAt = now,
                });
        }

        var places = await StockPlaceLookup.VisibleAsync(_db, tenantId, _user, ct);
        var response = StockTransferRead.ToResponse(transfer, request.Lines.Select((l, i) => new StockTransferLineResponse
        {
            LineNumber = i + 1, ProductVariantId = l.ProductVariantId, ProductName = variants[l.ProductVariantId].Name,
            Sku = variants[l.ProductVariantId].Sku, Quantity = l.Quantity,
        }).ToList(), places, null);

        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE posted_operations SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
            WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {key}", ct);
        await _db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return Result<StockTransfer_Response>.Success(response);
    }

    private static string Fingerprint(PostStockTransfer_Command r)
    {
        var sb = new StringBuilder();
        sb.Append(r.FromKind).Append(':').Append(r.FromLocationId.ToString("D")).Append('>')
          .Append(r.ToKind).Append(':').Append(r.ToLocationId.ToString("D")).Append('|');
        foreach (var l in r.Lines.OrderBy(l => l.ProductVariantId))
            sb.Append(l.ProductVariantId.ToString("D")).Append('=').Append(l.Quantity.ToString("0.###", CultureInfo.InvariantCulture)).Append('|');
        sb.Append("note=").Append(JsonSerializer.Serialize(r.Note?.Trim()));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}

internal static class StockTransferRead
{
    public static StockTransfer_Response ToResponse(StockTransfer t, List<StockTransferLineResponse> lines, List<StockPlaceItem> places, string? createdBy) => new()
    {
        StockTransferId = t.Id,
        TransferNumber = t.TransferNumber,
        FromKind = t.FromKind, FromLocationId = t.FromLocationId, FromLabel = StockPlaceLookup.LabelOf(places, t.FromKind, t.FromLocationId),
        ToKind = t.ToKind, ToLocationId = t.ToLocationId, ToLabel = StockPlaceLookup.LabelOf(places, t.ToKind, t.ToLocationId),
        Note = t.Note,
        CreatedByName = createdBy,
        PostedAt = t.PostedAt,
        Lines = lines,
    };
}

public class ListStockTransfers_Query : IRequest<Result<ListStockTransfers_Response>>
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public class ListStockTransfers_Response
{
    public List<StockTransfer_Response> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class ListStockTransfers_Handler : IRequestHandler<ListStockTransfers_Query, Result<ListStockTransfers_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public ListStockTransfers_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<ListStockTransfers_Response>> Handle(ListStockTransfers_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var query = _db.StockTransfers.AsNoTracking().Where(t => t.TenantId == tenantId);
        var visible = await ShopScopeService.VisibleShopIdsAsync(_db, tenantId, _user.UserId, _user.Role, ct);
        if (visible is not null)
        {
            var ids = visible.ToList();
            query = query.Where(t => ids.Contains(t.FromShopId) || ids.Contains(t.ToShopId));
        }
        var total = await query.CountAsync(ct);
        var transfers = await query.OrderByDescending(t => t.PostedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Include(t => t.Lines).ToListAsync(ct);
        var places = await StockPlaceLookup.VisibleAsync(_db, tenantId, _user, ct);
        var userIds = transfers.Select(t => t.CreatedByUserId).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Result<ListStockTransfers_Response>.Success(new ListStockTransfers_Response
        {
            Items = transfers.Select(t => StockTransferRead.ToResponse(t,
                t.Lines.OrderBy(l => l.LineNumber).Select(l => new StockTransferLineResponse
                {
                    LineNumber = l.LineNumber, ProductVariantId = l.ProductVariantId, ProductName = l.ProductName, Sku = l.Sku, Quantity = l.Quantity,
                }).ToList(), places, names.GetValueOrDefault(t.CreatedByUserId))).ToList(),
            TotalCount = total, Page = page, PageSize = pageSize,
        });
    }
}
