using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Inventory;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Deliveries;

// W4 slice 6 (NR-03, NR-09, NR-14, OPS-08; checks W4-01, W4-04): cross-shop delivery of a Shop 1 bill from Shop 2.
//   - Create (a user who can sell at the billing shop): choose the bill, the supplying shop or godown and the lines
//     and quantities still to be delivered. No stock or money moves.
//   - The delivery list shows a task to users of the billing shop and of the supplying shop, with only what is
//     needed to deliver: bill number, billing shop, place, customer contact, items and quantities (no prices,
//     no payment).
//   - Delivered (a user who can sell or manage stock at the supplying shop): the goods leave the supplying place
//     once and are added back to the billing shop's place count (the sale took them from there). The company
//     stock, the sale, the invoice and every ledger stay as they are: no second sale and no second receivable.
//   - Failed attempt: the task stays Pending with the reason (recoverable); try again or cancel.
//   - Cancel (owner/manager of the billing shop): only while Pending.
//   - Between two legal entities: refused until DEC-01 (the counterpart document between the entities) is approved.

public static class DeliveryErrors
{
    public const string Invalid = "delivery_invalid";
    public const string NotFound = "delivery_not_found";
    public const string Forbidden = "delivery_forbidden";
    public const string CrossEntity = "cross_entity_blocked";
    public const string NotPending = "delivery_not_pending";
    public const string TooMuch = "delivery_quantity_too_high";
    /// <summary>W5 slice 0 (W4 review 5.2, GAP-W4-006): the supplying place does not have the goods.</summary>
    public const string StockShort = "delivery_stock_short";
}

public class DeliveryLineItem
{
    public Guid SaleItemId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public string? UnitCode { get; set; }
}

public class DeliveryEventItem
{
    public string Kind { get; set; } = string.Empty;
    public string? Note { get; set; }
    public string By { get; set; } = string.Empty;
    public DateTime At { get; set; }
}

/// <summary>A delivery task as shown on the delivery list: no prices and no payment details.</summary>
public class DeliveryTaskItem
{
    public Guid DeliveryTaskId { get; set; }
    public string TaskNumber { get; set; } = string.Empty;
    public string InvoiceNumber { get; set; } = string.Empty;
    public string IssuingShop { get; set; } = string.Empty;
    public string IssuingLegalEntity { get; set; } = string.Empty;
    public Guid IssuingShopId { get; set; }
    public string SupplyingShop { get; set; } = string.Empty;
    public string SupplyingPlace { get; set; } = string.Empty;
    public Guid SupplyingShopId { get; set; }
    public string State { get; set; } = string.Empty;
    public string? CustomerName { get; set; }
    public string? CustomerMobile { get; set; }
    public string? DeliveryAddress { get; set; }
    public string? Note { get; set; }
    public int FailedAttempts { get; set; }
    public string? LastFailureReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public string? ReceivedBy { get; set; }
    public string? CancelReason { get; set; }
    public bool CanDeliver { get; set; }   // the user may mark it delivered / failed
    public bool CanCancel { get; set; }    // the user may cancel it
    public List<DeliveryLineItem> Lines { get; set; } = new();
    public List<DeliveryEventItem> Events { get; set; } = new();
}

internal static class DeliveryAccess
{
    public static Task<bool> CanSeeAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user, Guid shopId, CancellationToken ct) =>
        ShopScopeService.UserHasAsync(db, tenantId, user.UserId, user.Role, shopId, ShopCapability.View, ct);

    public static async Task<bool> CanDeliverAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user, Guid shopId, CancellationToken ct) =>
        await ShopScopeService.UserHasAsync(db, tenantId, user.UserId, user.Role, shopId, ShopCapability.Sell, ct)
        || await ShopScopeService.UserHasAsync(db, tenantId, user.UserId, user.Role, shopId, ShopCapability.ManageStock, ct);

    public static async Task<bool> CanCancelAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user, Guid shopId, CancellationToken ct) =>
        RoleNames.IsManagerOrAbove(user.Role) && await CanSeeAsync(db, tenantId, user, shopId, ct);
}

internal static class DeliveryRead
{
    public static async Task<List<DeliveryTaskItem>> ToItemsAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user,
        List<DeliveryTask> tasks, bool withEvents, CancellationToken ct)
    {
        var shopIds = tasks.SelectMany(t => new[] { t.IssuingShopId, t.SupplyingShopId }).Distinct().ToList();
        var shops = await db.Shops.AsNoTracking().Where(s => s.TenantId == tenantId && shopIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => new { s.Code, s.Name, s.LegalEntityId }, ct);
        var entityIds = shops.Values.Select(s => s.LegalEntityId).Distinct().ToList();
        var entities = await db.LegalEntities.AsNoTracking().Where(e => entityIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var godownIds = tasks.Where(t => t.SupplyingKind == StockLocationKind.Godown).Select(t => t.SupplyingLocationId).Distinct().ToList();
        var godowns = await db.Godowns.AsNoTracking().Where(g => godownIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Code + " · " + g.Name, ct);
        var taskIds = tasks.Select(t => t.Id).ToList();
        var lines = await db.DeliveryTaskLines.AsNoTracking().Where(l => taskIds.Contains(l.DeliveryTaskId)).OrderBy(l => l.LineNumber).ToListAsync(ct);
        var events = withEvents
            ? await db.DeliveryTaskEvents.AsNoTracking().Where(e => taskIds.Contains(e.DeliveryTaskId)).OrderBy(e => e.At).ToListAsync(ct)
            : new List<DeliveryTaskEvent>();
        var userIds = events.Select(e => e.ByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        string ShopName(Guid id) => shops.TryGetValue(id, out var s) ? $"{s.Code} · {s.Name}" : string.Empty;
        var result = new List<DeliveryTaskItem>();
        foreach (var t in tasks)
        {
            var pending = t.State == DeliveryTaskState.Pending;
            result.Add(new DeliveryTaskItem
            {
                DeliveryTaskId = t.Id, TaskNumber = t.TaskNumber, InvoiceNumber = t.InvoiceNumber,
                IssuingShopId = t.IssuingShopId, IssuingShop = ShopName(t.IssuingShopId),
                IssuingLegalEntity = entities.GetValueOrDefault(t.IssuingLegalEntityId, string.Empty),
                SupplyingShopId = t.SupplyingShopId, SupplyingShop = ShopName(t.SupplyingShopId),
                SupplyingPlace = t.SupplyingKind == StockLocationKind.Godown
                    ? "Godown " + godowns.GetValueOrDefault(t.SupplyingLocationId, string.Empty)
                    : "Shop " + ShopName(t.SupplyingShopId),
                State = t.State.ToString(), CustomerName = t.CustomerName, CustomerMobile = t.CustomerMobile,
                DeliveryAddress = t.DeliveryAddress, Note = t.Note, FailedAttempts = t.FailedAttempts,
                LastFailureReason = t.LastFailureReason, CreatedAt = t.CreatedAt, DeliveredAt = t.DeliveredAt,
                ReceivedBy = t.ReceivedBy, CancelReason = t.CancelReason,
                CanDeliver = pending && await DeliveryAccess.CanDeliverAsync(db, tenantId, user, t.SupplyingShopId, ct),
                CanCancel = pending && await DeliveryAccess.CanCancelAsync(db, tenantId, user, t.IssuingShopId, ct),
                Lines = lines.Where(l => l.DeliveryTaskId == t.Id).Select(l => new DeliveryLineItem
                {
                    SaleItemId = l.SaleItemId, ProductName = l.ProductName, Sku = l.Sku, Quantity = l.Quantity, UnitCode = l.UnitCode,
                }).ToList(),
                Events = events.Where(e => e.DeliveryTaskId == t.Id).Select(e => new DeliveryEventItem
                {
                    Kind = e.Kind, Note = e.Note, By = names.GetValueOrDefault(e.ByUserId, string.Empty), At = e.At,
                }).ToList(),
            });
        }
        return result;
    }

    /// <summary>Quantity of each sale line that is sold, already on a (not cancelled) task, and returned.</summary>
    public static async Task<Dictionary<Guid, (decimal Sold, decimal Tasked, decimal Returned)>> LineQuantitiesAsync(
        IAppDbContext db, Guid tenantId, Guid saleId, CancellationToken ct)
    {
        var sold = await db.SaleItems.AsNoTracking().Where(i => i.TenantId == tenantId && i.SaleId == saleId)
            .Select(i => new { i.Id, i.Quantity }).ToListAsync(ct);
        var ids = sold.Select(s => s.Id).ToList();
        var tasked = await (
            from l in db.DeliveryTaskLines
            join t in db.DeliveryTasks on l.DeliveryTaskId equals t.Id
            where l.TenantId == tenantId && ids.Contains(l.SaleItemId) && t.State != DeliveryTaskState.Cancelled
            select new { l.SaleItemId, l.Quantity }).ToListAsync(ct);
        var returned = await db.SaleReturnItems.AsNoTracking()
            .Where(r => r.TenantId == tenantId && ids.Contains(r.OriginalSaleItemId))
            .Select(r => new { r.OriginalSaleItemId, r.ReturnQuantity }).ToListAsync(ct);
        return sold.ToDictionary(s => s.Id, s => (
            s.Quantity,
            tasked.Where(x => x.SaleItemId == s.Id).Sum(x => x.Quantity),
            returned.Where(x => x.OriginalSaleItemId == s.Id).Sum(x => x.ReturnQuantity)));
    }

    public static void Event(IAppDbContext db, Guid tenantId, Guid taskId, string kind, string? note, Guid userId, DateTime at) =>
        db.DeliveryTaskEvents.Add(new DeliveryTaskEvent { TenantId = tenantId, DeliveryTaskId = taskId, Kind = kind, Note = note, ByUserId = userId, At = at });
}

// ---------------------------------------------------------------------------------------------------------------
// The bill to deliver: its lines with what is still to be delivered.

public class DeliverableLine
{
    public Guid SaleItemId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal Sold { get; set; }
    public decimal OnDeliveries { get; set; }
    public decimal Returned { get; set; }
    public decimal Remaining { get; set; }
}

public class DeliverableBill
{
    public Guid SaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public Guid IssuingShopId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerMobile { get; set; }
    public List<DeliverableLine> Lines { get; set; } = new();
}

public class GetDeliverableBill_Query : IRequest<Result<DeliverableBill>>
{
    public string InvoiceNumber { get; set; } = string.Empty;
}

public class GetDeliverableBill_Handler : IRequestHandler<GetDeliverableBill_Query, Result<DeliverableBill>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetDeliverableBill_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<DeliverableBill>> Handle(GetDeliverableBill_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var number = (request.InvoiceNumber ?? string.Empty).Trim();
        var invoice = await _db.Invoices.AsNoTracking().Where(i => i.TenantId == tenantId && i.InvoiceNumber == number)
            .Select(i => new { i.SaleId, i.InvoiceNumber, i.CustomerNameSnapshot, i.CustomerMobileSnapshot }).FirstOrDefaultAsync(ct);
        if (invoice is null) return Result<DeliverableBill>.Failure("No bill with that number.", DeliveryErrors.NotFound);
        var sale = await _db.Sales.AsNoTracking().Where(s => s.Id == invoice.SaleId && s.TenantId == tenantId)
            .Select(s => new { s.ShopId, s.VoidedAt }).FirstAsync(ct);
        if (sale.ShopId is not Guid shopId || !await DeliveryAccess.CanDeliverAsync(_db, tenantId, _user, shopId, ct))
            return Result<DeliverableBill>.Failure("You cannot arrange deliveries for that bill's shop.", DeliveryErrors.Forbidden);
        if (sale.VoidedAt is not null) return Result<DeliverableBill>.Failure("This bill was voided.", DeliveryErrors.Invalid);

        var q = await DeliveryRead.LineQuantitiesAsync(_db, tenantId, invoice.SaleId, ct);
        var items = await _db.SaleItems.AsNoTracking().Where(i => i.SaleId == invoice.SaleId)
            .Select(i => new { i.Id, Name = i.ProductNameSnapshot ?? i.ProductVariant.Product.Name, Sku = i.SkuSnapshot ?? i.ProductVariant.Sku })
            .ToListAsync(ct);
        return Result<DeliverableBill>.Success(new DeliverableBill
        {
            SaleId = invoice.SaleId, InvoiceNumber = invoice.InvoiceNumber, IssuingShopId = shopId,
            CustomerName = invoice.CustomerNameSnapshot, CustomerMobile = invoice.CustomerMobileSnapshot,
            Lines = items.Select(i =>
            {
                var (sold, tasked, returned) = q[i.Id];
                return new DeliverableLine
                {
                    SaleItemId = i.Id, ProductName = i.Name, Sku = i.Sku, Sold = sold, OnDeliveries = tasked, Returned = returned,
                    Remaining = Math.Max(0m, sold - tasked - returned),
                };
            }).ToList(),
        });
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Create a delivery task.

public class DeliveryLineInput
{
    public Guid SaleItemId { get; set; }
    public decimal Quantity { get; set; }
}

public class CreateDeliveryTask_Command : IRequest<Result<DeliveryTaskItem>>
{
    public Guid SaleId { get; set; }
    public StockLocationKind SupplyingKind { get; set; } = StockLocationKind.Shop;
    public Guid SupplyingLocationId { get; set; }
    public List<DeliveryLineInput> Lines { get; set; } = new();
    public string? CustomerName { get; set; }
    public string? CustomerMobile { get; set; }
    public string? DeliveryAddress { get; set; }
    public string? Note { get; set; }

    // W4 slice 8: from the Idempotency-Key header only.
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

public class CreateDeliveryTask_Handler : IRequestHandler<CreateDeliveryTask_Command, Result<DeliveryTaskItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public CreateDeliveryTask_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<DeliveryTaskItem>> Handle(CreateDeliveryTask_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<DeliveryTaskItem> Fail(string message, string code) => Result<DeliveryTaskItem>.Failure(message, code);
        static string? Clean(string? v, int max) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().Length <= max ? v.Trim() : v.Trim()[..max];

        if (request.Lines.Count == 0) return Fail("Choose at least one item to deliver.", DeliveryErrors.Invalid);
        if (request.Lines.Select(l => l.SaleItemId).Distinct().Count() != request.Lines.Count)
            return Fail("An item can be on the delivery only once.", DeliveryErrors.Invalid);
        if (request.Lines.Any(l => l.Quantity <= 0m || decimal.Round(l.Quantity, 3) != l.Quantity))
            return Fail("Each quantity must be more than zero, with at most 3 decimals.", DeliveryErrors.Invalid);

        var sale = await _db.Sales.AsNoTracking().Where(s => s.Id == request.SaleId && s.TenantId == tenantId)
            .Select(s => new { s.Id, s.ShopId, s.VoidedAt }).FirstOrDefaultAsync(ct);
        if (sale is null) return Fail("Bill not found.", DeliveryErrors.NotFound);
        if (sale.ShopId is not Guid issuingShopId) return Fail("This bill was made before shops were set up.", DeliveryErrors.Invalid);
        if (!await DeliveryAccess.CanDeliverAsync(_db, tenantId, _user, issuingShopId, ct))
            return Fail("You cannot arrange deliveries for that bill's shop.", DeliveryErrors.Forbidden);
        if (sale.VoidedAt is not null) return Fail("This bill was voided.", DeliveryErrors.Invalid);

        var place = await StockPlacementService.FindPlaceAsync(_db, tenantId, request.SupplyingKind, request.SupplyingLocationId, ct);
        if (place is null) return Fail("The shop or godown that gives the goods was not found or is not active.", DeliveryErrors.Invalid);
        if (place.ShopId == issuingShopId)
            return Fail("The goods are given from the same shop that made the bill; no delivery task is needed.", DeliveryErrors.Invalid);

        var issuingEntity = await _db.Shops.AsNoTracking().Where(s => s.Id == issuingShopId).Select(s => s.LegalEntityId).FirstAsync(ct);
        var supplyingEntity = await _db.Shops.AsNoTracking().Where(s => s.Id == place.ShopId).Select(s => s.LegalEntityId).FirstAsync(ct);
        if (issuingEntity != supplyingEntity)
            return Fail("The two shops belong to different legal entities. A delivery between entities needs the document between them, "
                        + "which waits for the customer's decision DEC-01, so it cannot be made yet.", DeliveryErrors.CrossEntity);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<DeliveryTaskItem>(
            _db, tenantId, request.OperationKey, OperationJournal.DeliveryCreate, OperationClaim.Fingerprint(request), ct);
        if (claimError is not null) return Fail(claimError, OperationClaim.KeyConflict);
        if (replay) return Result<DeliveryTaskItem>.Success(stored!);
        // One delivery change per bill at a time, so two tasks cannot both take the same remaining quantity.
        await _db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM sales WHERE ""Id"" = {sale.Id} AND ""TenantId"" = {tenantId} FOR UPDATE", ct);

        var q = await DeliveryRead.LineQuantitiesAsync(_db, tenantId, sale.Id, ct);
        var saleItems = await _db.SaleItems.AsNoTracking().Where(i => i.SaleId == sale.Id)
            .Select(i => new { i.Id, i.ProductVariantId, Name = i.ProductNameSnapshot ?? i.ProductVariant.Product.Name,
                               Sku = i.SkuSnapshot ?? i.ProductVariant.Sku, i.EnteredUnitCode })
            .ToDictionaryAsync(i => i.Id, ct);
        foreach (var line in request.Lines)
        {
            if (!saleItems.TryGetValue(line.SaleItemId, out var item)) return Fail("An item is not on this bill.", DeliveryErrors.Invalid);
            var (sold, tasked, returned) = q[line.SaleItemId];
            var remaining = sold - tasked - returned;
            if (line.Quantity > remaining)
                return Fail($"{item.Name}: only {Math.Max(0m, remaining):0.###} is still to be delivered on this bill.", DeliveryErrors.TooMuch);
        }

        var invoice = await _db.Invoices.AsNoTracking().Where(i => i.SaleId == sale.Id)
            .Select(i => new { i.InvoiceNumber, i.CustomerNameSnapshot, i.CustomerMobileSnapshot }).FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var task = new DeliveryTask
        {
            TenantId = tenantId,
            TaskNumber = await DocumentNumbers.NextAsync(_db, tenantId, "DLV", ct),
            SaleId = sale.Id,
            InvoiceNumber = invoice?.InvoiceNumber ?? sale.Id.ToString("N")[..8],
            IssuingShopId = issuingShopId,
            IssuingLegalEntityId = issuingEntity,
            SupplyingShopId = place.ShopId,
            SupplyingKind = place.Kind,
            SupplyingLocationId = place.LocationId,
            State = DeliveryTaskState.Pending,
            CustomerName = Clean(request.CustomerName, 200) ?? invoice?.CustomerNameSnapshot,
            CustomerMobile = Clean(request.CustomerMobile, 20) ?? invoice?.CustomerMobileSnapshot,
            DeliveryAddress = Clean(request.DeliveryAddress, 500),
            Note = Clean(request.Note, 500),
            CreatedByUserId = _user.UserId,
            CreatedAt = now,
        };
        var n = 0;
        foreach (var line in request.Lines)
        {
            var item = saleItems[line.SaleItemId];
            task.Lines.Add(new DeliveryTaskLine
            {
                TenantId = tenantId, DeliveryTaskId = task.Id, LineNumber = ++n, SaleItemId = item.Id, ProductVariantId = item.ProductVariantId,
                ProductName = item.Name, Sku = item.Sku, Quantity = line.Quantity, UnitCode = item.EnteredUnitCode,
            });
        }
        _db.DeliveryTasks.Add(task);
        DeliveryRead.Event(_db, tenantId, task.Id, "Created", $"From {place.Kind} for bill {task.InvoiceNumber}", _user.UserId, now);
        _audit.LogInTransaction(AuditAction.DeliveryTaskChanged, "DeliveryTask",
            $"Delivery {task.TaskNumber} created for bill {task.InvoiceNumber}: {task.Lines.Count} line(s) from shop {place.ShopId}.", task.Id);
        await _db.SaveChangesAsync(ct);
        var created = (await DeliveryRead.ToItemsAsync(_db, tenantId, _user, new List<DeliveryTask> { task }, true, ct))[0];
        await OperationClaim.StoreAsync(_db, tenantId, request.OperationKey, created, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<DeliveryTaskItem>.Success(created);
    }
}

// ---------------------------------------------------------------------------------------------------------------
// The delivery list (scoped to the shops the user can see).

public class ListDeliveries_Query : IRequest<Result<List<DeliveryTaskItem>>>
{
    public Guid? ShopId { get; set; }
    public DeliveryTaskState? State { get; set; }
    public Guid? SaleId { get; set; }   // W4 slice 7: the deliveries of one bill (for a return)
}

public class ListDeliveries_Handler : IRequestHandler<ListDeliveries_Query, Result<List<DeliveryTaskItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IShopScopeService _scope;

    public ListDeliveries_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IShopScopeService scope)
    {
        _db = db; _tenant = tenant; _user = user; _scope = scope;
    }

    public async Task<Result<List<DeliveryTaskItem>>> Handle(ListDeliveries_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var scope = await _scope.GetScopeAsync(ShopCapability.View, ct);
        var query = _db.DeliveryTasks.AsNoTracking().Where(t => t.TenantId == tenantId);
        if (!scope.AllShops)
        {
            var ids = scope.ShopIds.ToList();
            query = query.Where(t => ids.Contains(t.IssuingShopId) || ids.Contains(t.SupplyingShopId));
        }
        if (request.ShopId is Guid shopId) query = query.Where(t => t.IssuingShopId == shopId || t.SupplyingShopId == shopId);
        if (request.State is DeliveryTaskState state) query = query.Where(t => t.State == state);
        if (request.SaleId is Guid saleId) query = query.Where(t => t.SaleId == saleId);
        var tasks = await query.OrderByDescending(t => t.CreatedAt).Take(200).ToListAsync(ct);
        return Result<List<DeliveryTaskItem>>.Success(await DeliveryRead.ToItemsAsync(_db, tenantId, _user, tasks, false, ct));
    }
}

public class GetDelivery_Query : IRequest<Result<DeliveryTaskItem>>
{
    public Guid DeliveryTaskId { get; set; }
}

public class GetDelivery_Handler : IRequestHandler<GetDelivery_Query, Result<DeliveryTaskItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetDelivery_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<DeliveryTaskItem>> Handle(GetDelivery_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var task = await _db.DeliveryTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == request.DeliveryTaskId && t.TenantId == tenantId, ct);
        // A task the user may not see is reported as not found.
        if (task is null || !(await DeliveryAccess.CanSeeAsync(_db, tenantId, _user, task.IssuingShopId, ct)
                              || await DeliveryAccess.CanSeeAsync(_db, tenantId, _user, task.SupplyingShopId, ct)))
            return Result<DeliveryTaskItem>.Failure("Delivery not found.", DeliveryErrors.NotFound);
        return Result<DeliveryTaskItem>.Success((await DeliveryRead.ToItemsAsync(_db, tenantId, _user, new List<DeliveryTask> { task }, true, ct))[0]);
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Delivered, failed attempt, cancel.

public enum DeliveryStep { Delivered, Failed, Cancel }

public class ChangeDelivery_Command : IRequest<Result<DeliveryTaskItem>>
{
    public Guid DeliveryTaskId { get; set; }
    public DeliveryStep Step { get; set; }
    /// <summary>Delivered: who received the goods (optional). Failed / Cancel: the reason (required).</summary>
    public string? Text { get; set; }

    // W4 slice 8: from the Idempotency-Key header only.
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

public class ChangeDelivery_Handler : IRequestHandler<ChangeDelivery_Command, Result<DeliveryTaskItem>>
{
    public const string MovementSource = "CrossShopDelivery";

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public ChangeDelivery_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<DeliveryTaskItem>> Handle(ChangeDelivery_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<DeliveryTaskItem> Fail(string message, string code) => Result<DeliveryTaskItem>.Failure(message, code);
        var text = string.IsNullOrWhiteSpace(request.Text) ? null : request.Text.Trim();
        if (text is { Length: > 300 }) return Fail("The text can be at most 300 letters.", DeliveryErrors.Invalid);
        if (request.Step != DeliveryStep.Delivered && (text is null || text.Length < 3))
            return Fail("Give the reason (at least 3 letters).", DeliveryErrors.Invalid);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<DeliveryTaskItem>(
            _db, tenantId, request.OperationKey, OperationJournal.DeliveryStep, OperationClaim.Fingerprint(request), ct);
        if (claimError is not null) return Fail(claimError, OperationClaim.KeyConflict);
        if (replay) return Result<DeliveryTaskItem>.Success(stored!);
        var task = await _db.DeliveryTasks
            .FromSqlInterpolated($@"SELECT * FROM delivery_tasks WHERE ""Id"" = {request.DeliveryTaskId} AND ""TenantId"" = {tenantId} FOR UPDATE")
            .IgnoreQueryFilters().FirstOrDefaultAsync(ct);
        if (task is null || !(await DeliveryAccess.CanSeeAsync(_db, tenantId, _user, task.IssuingShopId, ct)
                              || await DeliveryAccess.CanSeeAsync(_db, tenantId, _user, task.SupplyingShopId, ct)))
            return Fail("Delivery not found.", DeliveryErrors.NotFound);

        var allowed = request.Step == DeliveryStep.Cancel
            ? await DeliveryAccess.CanCancelAsync(_db, tenantId, _user, task.IssuingShopId, ct)
            : await DeliveryAccess.CanDeliverAsync(_db, tenantId, _user, task.SupplyingShopId, ct);
        if (!allowed)
            return Fail(request.Step == DeliveryStep.Cancel
                ? "Only an owner or manager of the shop that made the bill can cancel a delivery."
                : "Only staff of the shop that gives the goods can mark this delivery.", DeliveryErrors.Forbidden);
        if (task.State != DeliveryTaskState.Pending)
            return Fail($"This delivery is already {task.State.ToString().ToLowerInvariant()}.", DeliveryErrors.NotPending);

        var now = DateTime.UtcNow;
        switch (request.Step)
        {
            case DeliveryStep.Failed:
                task.FailedAttempts += 1;
                task.LastFailureReason = text;
                task.LastFailedAt = now;
                DeliveryRead.Event(_db, tenantId, task.Id, "AttemptFailed", text, _user.UserId, now);
                break;
            case DeliveryStep.Cancel:
                task.State = DeliveryTaskState.Cancelled;
                task.CancelledAt = now;
                task.CancelledByUserId = _user.UserId;
                task.CancelReason = text;
                DeliveryRead.Event(_db, tenantId, task.Id, "Cancelled", text, _user.UserId, now);
                break;
            case DeliveryStep.Delivered:
                var issuing = await StockPlacementService.FindPlaceAsync(_db, tenantId, StockLocationKind.Shop, task.IssuingShopId, ct);
                var supplying = await StockPlacementService.FindPlaceAsync(_db, tenantId, task.SupplyingKind, task.SupplyingLocationId, ct);
                if (issuing is null || supplying is null)
                    return Fail("One of the shops or the godown is no longer active.", DeliveryErrors.Invalid);
                var defaultPlace = await StockPlacementService.DefaultPlaceAsync(_db, tenantId, ct);
                var lines = await _db.DeliveryTaskLines.AsNoTracking().Where(l => l.DeliveryTaskId == task.Id)
                    .OrderBy(l => l.ProductVariantId).ThenBy(l => l.LineNumber).ToListAsync(ct);

                // W5 slice 0 (W4 review 5.2, GAP-W4-006): the safe default refuses the delivery when the supplying
                // place does not have enough stock. A warning or an exception line is not an authorization for
                // negative stock; no approved exception policy exists, so nothing is moved. Both place rows of each
                // item are locked (in one fixed order) before the check, so two deliveries cannot both pass it.
                var supplyingName = await StockPlacementService.PlaceNameAsync(_db, tenantId, supplying, ct);
                foreach (var need in lines.GroupBy(l => l.ProductVariantId).OrderBy(g => g.Key))
                {
                    await StockPlacementService.EnsurePlacedAsync(_db, tenantId, need.Key, defaultPlace!,
                        await StockPlacementService.CompanyQuantityAsync(_db, tenantId, need.Key, ct), _user.UserId, ct);
                    var available = await StockPlacementService.LockAndReadAsync(_db, tenantId, need.Key, supplying, issuing, ct);
                    var wanted = need.Sum(l => l.Quantity);
                    if (available < wanted)
                    {
                        var first = need.First();
                        return Fail($"Not enough stock at {supplyingName}: {first.ProductName} ({first.Sku}) needs {wanted:0.###}, "
                                    + $"only {Math.Max(available, 0m):0.###} there. Move stock to {supplyingName} first (stock transfer), "
                                    + "or give the goods from another place.", DeliveryErrors.StockShort);
                    }
                }

                foreach (var line in lines)
                {
                    // Fixed order (billing shop, then supplying place) for every line.
                    foreach (var (at, change) in new[] { (issuing, line.Quantity), (supplying, -line.Quantity) })
                    {
                        var after = await StockPlacementService.AddAsync(_db, tenantId, line.ProductVariantId, at, change, ct);
                        _db.LocationStockMovements.Add(new LocationStockMovement
                        {
                            TenantId = tenantId, ProductVariantId = line.ProductVariantId, LocationKind = at.Kind, LocationId = at.LocationId,
                            QuantityChange = change, QuantityAfter = after, Source = MovementSource, ReferenceId = task.Id,
                            Note = $"Delivery {task.TaskNumber} for bill {task.InvoiceNumber}", CreatedByUserId = _user.UserId, OccurredAt = now,
                        });
                    }
                }
                task.State = DeliveryTaskState.Delivered;
                task.DeliveredAt = now;
                task.DeliveredByUserId = _user.UserId;
                task.ReceivedBy = text;
                DeliveryRead.Event(_db, tenantId, task.Id, "Delivered", text is null ? null : "Received by " + text, _user.UserId, now);
                break;
        }
        task.UpdatedAt = now;
        _audit.LogInTransaction(AuditAction.DeliveryTaskChanged, "DeliveryTask",
            $"Delivery {task.TaskNumber} (bill {task.InvoiceNumber}): {request.Step}" + (text is null ? "." : $" - {text}."), task.Id);
        await _db.SaveChangesAsync(ct);
        var changed = (await DeliveryRead.ToItemsAsync(_db, tenantId, _user, new List<DeliveryTask> { task }, true, ct))[0];
        await OperationClaim.StoreAsync(_db, tenantId, request.OperationKey, changed, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<DeliveryTaskItem>.Success(changed);
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Places that can give the goods for a bill: the other active shops of the SAME legal entity and their godowns.
// (A billing cashier may not see those shops otherwise; only their names are shown.)

public class DeliveryPlace
{
    public StockLocationKind Kind { get; set; }
    public Guid LocationId { get; set; }
    public Guid ShopId { get; set; }
    public string Label { get; set; } = string.Empty;
}

public class GetDeliveryPlaces_Query : IRequest<Result<List<DeliveryPlace>>>
{
    public Guid SaleId { get; set; }
}

public class GetDeliveryPlaces_Handler : IRequestHandler<GetDeliveryPlaces_Query, Result<List<DeliveryPlace>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetDeliveryPlaces_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<List<DeliveryPlace>>> Handle(GetDeliveryPlaces_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var shopId = await _db.Sales.AsNoTracking().Where(s => s.Id == request.SaleId && s.TenantId == tenantId).Select(s => s.ShopId).FirstOrDefaultAsync(ct);
        if (shopId is not Guid billingShop || !await DeliveryAccess.CanDeliverAsync(_db, tenantId, _user, billingShop, ct))
            return Result<List<DeliveryPlace>>.Failure("Bill not found.", DeliveryErrors.NotFound);
        var entity = await _db.Shops.AsNoTracking().Where(s => s.Id == billingShop).Select(s => s.LegalEntityId).FirstAsync(ct);
        var shops = await _db.Shops.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.IsActive && s.LegalEntityId == entity && s.Id != billingShop)
            .OrderBy(s => s.Code).Select(s => new { s.Id, s.Code, s.Name }).ToListAsync(ct);
        var ids = shops.Select(s => s.Id).ToList();
        var godowns = await _db.Godowns.AsNoTracking().Where(g => g.TenantId == tenantId && g.IsActive && ids.Contains(g.ShopId))
            .OrderBy(g => g.Code).Select(g => new { g.Id, g.ShopId, g.Code, g.Name }).ToListAsync(ct);
        var result = new List<DeliveryPlace>();
        foreach (var s in shops)
        {
            result.Add(new DeliveryPlace { Kind = StockLocationKind.Shop, LocationId = s.Id, ShopId = s.Id, Label = $"Shop {s.Code} · {s.Name}" });
            result.AddRange(godowns.Where(g => g.ShopId == s.Id).Select(g => new DeliveryPlace
            {
                Kind = StockLocationKind.Godown, LocationId = g.Id, ShopId = s.Id, Label = $"Godown {g.Code} · {g.Name} (shop {s.Code})",
            }));
        }
        return Result<List<DeliveryPlace>>.Success(result);
    }
}
