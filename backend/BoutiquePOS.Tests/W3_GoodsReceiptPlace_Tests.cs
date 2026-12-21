using BoutiquePOS.Application.Features.GoodsReceipts.Create;
using BoutiquePOS.Application.Features.Inventory.StockPlaces;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W3 slice 1 (GAP-W2-009; NR-11, NR-14; part of check W3-01): goods are received at a chosen shop or
// godown (default: the main place); the user needs ManageStock in the shop that owns the place; a
// receipt needs an operation key and a retry replays it without adding stock again; two receipts
// against the same purchase order at once never receive more than was ordered. The sum over places
// always equals the company quantity. Synthetic data, committed under fresh tenants.
public class W3_GoodsReceiptPlace_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, As ManagerB, Guid ShopA, Guid ShopB, Guid GodownB,
        Guid VariantId, Guid PoId, Guid PoLineId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // Shops S1 (main place) and S2 with godown G2; the manager has ManageStock only in S2.
    // One item, no stock yet; an approved purchase order for 20 units at 100.
    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var managerB = new As(Guid.NewGuid(), "StoreManager");

        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.AddRange(
            new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true },
            new User { Id = managerB.UserId, TenantId = tid, Email = $"manager-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Manager", Role = UserRole.StoreManager, IsActive = true });
        var entity = new LegalEntity { TenantId = tid, Name = "Demo Paints Pvt Ltd" };
        var shopA = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Main shop" };
        var shopB = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S2", Name = "Town shop" };
        var godownB = new Godown { TenantId = tid, ShopId = shopB.Id, Code = "G2", Name = "Town godown" };
        db.LegalEntities.Add(entity);
        db.Shops.AddRange(shopA, shopB);
        db.Godowns.Add(godownB);
        db.UserShopGrants.Add(new UserShopGrant
        {
            TenantId = tid, UserId = managerB.UserId, ShopId = shopB.Id, Capability = ShopCapability.ManageStock, GrantedByUserId = owner.UserId,
        });

        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W3", Name = "Demo Paint Distributors", CreatedByUserId = owner.UserId };
        var category = new Category { TenantId = tid, Name = "Emulsion" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Demo emulsion 4L", ProductCode = "EMU4", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "EMU-4L-WHT", CostPrice = 100m, SellingPrice = 160m, IsActive = true };
        var po = new PurchaseOrder { TenantId = tid, PoNumber = "PO-W3-1", Status = PurchaseOrderStatus.Approved, SupplierId = supplier.Id, CreatedByUserId = owner.UserId };
        var poLine = new PurchaseOrderLineItem
        {
            TenantId = tid, PurchaseOrderId = po.Id, ProductVariantId = variant.Id, OrderedQuantity = 20m, ExpectedCostPrice = 100m, LineTotal = 2000m,
        };
        po.LineItems.Add(poLine);
        db.Suppliers.Add(supplier);
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync();

        return new Seeded(tenant, owner, managerB, shopA.Id, shopB.Id, godownB.Id, variant.Id, po.Id, poLine.Id);
    }

    private static GoodsReceipt_Create_Command Receive(Seeded s, int qty, StockLocationKind? kind = null, Guid? place = null, string? key = null) => new()
    {
        OperationKey = key ?? "w3-gr-" + Guid.NewGuid().ToString("N")[..12],
        PurchaseOrderId = s.PoId,
        ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow),
        ReceivingKind = kind,
        ReceivingLocationId = place,
        LineItems = new List<GoodsReceipt_LineItem_Dto> { new() { PurchaseOrderLineItemId = s.PoLineId, ReceivedQuantity = qty, ActualCostPrice = 100m } },
    };

    private static GoodsReceipt_Create_Handler Handler(BoutiqueDbContext db, Seeded s, ICurrentUserContext user) =>
        new(db, s.Tenant, user, new NoAudit());

    private static async Task<decimal> AtAsync(BoutiqueDbContext db, Seeded s, StockLocationKind kind, Guid id)
    {
        var r = await new GetStockAtPlace_Handler(db, s.Tenant, s.Owner).Handle(new GetStockAtPlace_Query { Kind = kind, LocationId = id }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!.Items.SingleOrDefault(i => i.ProductVariantId == s.VariantId)?.QuantityHere ?? 0m;
    }

    private static async Task<decimal> CompanyAsync(BoutiqueDbContext db, Seeded s) =>
        await db.InventoryStocks.AsNoTracking().Where(i => i.ProductVariantId == s.VariantId).SumAsync(i => i.QuantityOnHand);

    private static async Task AssertBalancedAsync(BoutiqueDbContext db, Seeded s)
    {
        var placed = await db.LocationStocks.AsNoTracking().Where(l => l.ProductVariantId == s.VariantId).SumAsync(l => l.QuantityOnHand);
        Assert.Equal(await CompanyAsync(db, s), placed);
    }

    [PostgreSqlC1Fact]
    public async Task Goods_are_received_at_the_chosen_place_with_stock_permission()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-gr-place");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        // No place given: the main place (S1).
        var first = await Handler(db, s, s.Owner).Handle(Receive(s, 5), default);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal("Shop", first.Data!.ReceivingKind);
        Assert.StartsWith("S1", first.Data.ReceivingLabel);

        // The S2 manager receives into S2's godown (ManageStock in S2).
        db.ChangeTracker.Clear();
        var toGodown = await Handler(db, s, s.ManagerB).Handle(Receive(s, 6, StockLocationKind.Godown, s.GodownB), default);
        Assert.True(toGodown.IsSuccess, toGodown.Error);
        Assert.Equal("Godown", toGodown.Data!.ReceivingKind);

        // ...but not into S1, where the manager has no ManageStock: refused, nothing changes.
        db.ChangeTracker.Clear();
        var denied = await Handler(db, s, s.ManagerB).Handle(Receive(s, 1, StockLocationKind.Shop, s.ShopA), default);
        Assert.False(denied.IsSuccess);
        Assert.Equal(GoodsReceiptErrors.Forbidden, denied.Code);
        // Nor by default (the main place is S1).
        var deniedDefault = await Handler(db, s, s.ManagerB).Handle(Receive(s, 1), default);
        Assert.Equal(GoodsReceiptErrors.Forbidden, deniedDefault.Code);
        // A place of another kind / unknown id is refused.
        var unknown = await Handler(db, s, s.Owner).Handle(Receive(s, 1, StockLocationKind.Godown, s.ShopA), default);
        Assert.Equal(GoodsReceiptErrors.PlaceNotFound, unknown.Code);

        db.ChangeTracker.Clear();
        Assert.Equal(5m, await AtAsync(db, s, StockLocationKind.Shop, s.ShopA));
        Assert.Equal(6m, await AtAsync(db, s, StockLocationKind.Godown, s.GodownB));
        Assert.Equal(0m, await AtAsync(db, s, StockLocationKind.Shop, s.ShopB));
        Assert.Equal(11m, await CompanyAsync(db, s));
        await AssertBalancedAsync(db, s);

        var receipts = await db.GoodsReceipts.AsNoTracking().OrderBy(g => g.CreatedAt).ToListAsync();
        Assert.Equal(2, receipts.Count);
        Assert.Equal(StockLocationKind.Godown, receipts[1].ReceivingLocationKind);
        Assert.Equal(s.GodownB, receipts[1].ReceivingLocationId);
        Assert.Equal(s.ShopB, receipts[1].ReceivingShopId);
        var placed = await db.LocationStockMovements.AsNoTracking()
            .Where(m => m.Source == nameof(MovementType.GoodsReceipt)).OrderBy(m => m.OccurredAt).ToListAsync();
        Assert.Equal(new[] { s.ShopA, s.GodownB }, placed.Select(m => m.LocationId).ToArray());
    }

    [PostgreSqlC1Fact]
    public async Task A_receipt_needs_a_key_and_a_retry_replays_without_adding_stock()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-gr-key");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        var noKey = Receive(s, 4);
        noKey.OperationKey = null;
        var refused = await Handler(db, s, s.Owner).Handle(noKey, default);
        Assert.Equal(GoodsReceiptErrors.Invalid, refused.Code);

        var first = await Handler(db, s, s.Owner).Handle(Receive(s, 4, StockLocationKind.Shop, s.ShopB, "w3-gr-fixed-key-1"), default);
        Assert.True(first.IsSuccess, first.Error);
        Assert.False(first.Data!.IsReplay);

        // Lost answer, same request again: the first receipt comes back; no stock is added.
        db.ChangeTracker.Clear();
        var replay = await Handler(db, s, s.Owner).Handle(Receive(s, 4, StockLocationKind.Shop, s.ShopB, "w3-gr-fixed-key-1"), default);
        Assert.True(replay.IsSuccess && replay.Data!.IsReplay, replay.Error);
        Assert.Equal(first.Data.ReceiptNumber, replay.Data.ReceiptNumber);
        Assert.Equal(first.Data.GoodsReceiptId, replay.Data.GoodsReceiptId);

        // The same key with a different request is refused.
        var other = await Handler(db, s, s.Owner).Handle(Receive(s, 3, StockLocationKind.Shop, s.ShopB, "w3-gr-fixed-key-1"), default);
        Assert.Equal(GoodsReceiptErrors.KeyConflict, other.Code);

        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.GoodsReceipts.AsNoTracking().CountAsync());
        Assert.Equal(4m, await CompanyAsync(db, s));
        Assert.Equal(4m, await AtAsync(db, s, StockLocationKind.Shop, s.ShopB));
        Assert.Equal(1, await db.InventoryLedger.AsNoTracking().CountAsync(l => l.MovementType == MovementType.GoodsReceipt));
        await AssertBalancedAsync(db, s);
    }

    [PostgreSqlC1Fact]
    public async Task Two_receipts_at_once_never_receive_more_than_ordered()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-gr-race");   // ordered 20

        async Task<bool> ReceiveAsync()
        {
            await using var db = new BoutiqueDbContext(options, s.Tenant);
            var r = await Handler(db, s, s.Owner).Handle(Receive(s, 15), default);
            return r.IsSuccess;
        }

        var results = await Task.WhenAll(ReceiveAsync(), ReceiveAsync());
        Assert.Equal(1, results.Count(ok => ok));

        await using var check = new BoutiqueDbContext(options, s.Tenant);
        var received = await check.GoodsReceiptLineItems.AsNoTracking().SumAsync(l => l.ReceivedQuantity);
        Assert.Equal(15m, received);
        Assert.Equal(15m, await CompanyAsync(check, s));
        await AssertBalancedAsync(check, s);
    }
}
