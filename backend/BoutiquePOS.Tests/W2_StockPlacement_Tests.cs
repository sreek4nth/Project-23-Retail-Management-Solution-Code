using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Inventory.StockPlaces;
using BoutiquePOS.Application.Features.Shifts.OpenShift;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W2 slice 8a/8b (NR-14; check W2-03): stock by place. A movement is placed at the bill's shop
// (sale) or the default place (stock entry); the first placement opens the item at the default
// place; transfers move stock between shops and godowns, need ManageStock in both shops, never
// take more than the "from" place has (also when two transfers run at once), and replay by key.
// The sum over places always equals the company quantity. Data is committed under fresh tenants.
public class W2_StockPlacement_Tests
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

    private sealed record Seeded(TenantContext Tenant, As Owner, As ManagerB, Guid ShopA, Guid ShopB, Guid CounterB, Guid GodownA, Guid VariantId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // Shops S1 (default: first by code) and S2, godown G1 of S1; one item with company stock 10.
    // Then a stock entry of +5 (ledger row) - placed at S1: opening 10 + 5 = 15.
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
        var counterB = new Counter { TenantId = tid, ShopId = shopB.Id, Code = "C1", Name = "Counter 1" };
        var godown = new Godown { TenantId = tid, ShopId = shopA.Id, Code = "G1", Name = "Back godown" };
        db.LegalEntities.Add(entity);
        db.Shops.AddRange(shopA, shopB);
        db.Counters.Add(counterB);
        db.Godowns.Add(godown);
        db.UserShopGrants.AddRange(
            new UserShopGrant { TenantId = tid, UserId = managerB.UserId, ShopId = shopB.Id, Capability = ShopCapability.ManageStock, GrantedByUserId = owner.UserId },
            new UserShopGrant { TenantId = tid, UserId = managerB.UserId, ShopId = shopB.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId });

        var category = new Category { TenantId = tid, Name = "Putty" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Wall putty", ProductCode = "PUT", HsnCode = "3214", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "PUT-1KG", CostPrice = 150m, SellingPrice = 250m, IsActive = true };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var stock = await db.InventoryStocks.SingleAsync(s => s.ProductVariantId == variant.Id);
        stock.QuantityOnHand = 15m;
        db.InventoryLedger.Add(new InventoryLedger
        {
            TenantId = tid, ProductVariantId = variant.Id, MovementType = MovementType.StockEntry, ReferenceId = Guid.NewGuid(),
            QuantityBefore = 10m, QuantityChange = 5m, QuantityAfter = 15m, Reason = "Stock entry +5", CreatedByUserId = owner.UserId, OccurredAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        return new Seeded(tenant, owner, managerB, shopA.Id, shopB.Id, counterB.Id, godown.Id, variant.Id);
    }

    private static PostStockTransfer_Command Move(StockLocationKind fromKind, Guid from, StockLocationKind toKind, Guid to, Guid variantId, decimal qty, string? key = null) => new()
    {
        OperationKey = key ?? "w2-trf-" + Guid.NewGuid().ToString("N")[..12],
        FromKind = fromKind, FromLocationId = from, ToKind = toKind, ToLocationId = to,
        Lines = new List<StockTransferLineInput> { new() { ProductVariantId = variantId, Quantity = qty } },
    };

    private static async Task<decimal> AtAsync(BoutiqueDbContext db, Seeded s, StockLocationKind kind, Guid id)
    {
        var r = await new GetStockAtPlace_Handler(db, s.Tenant, s.Owner).Handle(new GetStockAtPlace_Query { Kind = kind, LocationId = id }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!.Items.Single(i => i.ProductVariantId == s.VariantId).QuantityHere;
    }

    private static async Task AssertBalancedAsync(BoutiqueDbContext db, Seeded s)
    {
        var company = await db.InventoryStocks.AsNoTracking().Where(i => i.ProductVariantId == s.VariantId).SumAsync(i => i.QuantityOnHand);
        var placed = await db.LocationStocks.AsNoTracking().Where(l => l.ProductVariantId == s.VariantId).SumAsync(l => l.QuantityOnHand);
        Assert.Equal(company, placed);
    }

    [PostgreSqlC1Fact]
    public async Task Stock_is_placed_by_shop_and_moved_by_transfer()
    {
        var options = Options();
        var s = await SeedAsync(options, "w2-place");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        // Opening at the default place (S1) + the stock entry there.
        Assert.Equal(15m, await AtAsync(db, s, StockLocationKind.Shop, s.ShopA));
        var sources = await db.LocationStockMovements.AsNoTracking().OrderBy(m => m.OccurredAt).Select(m => m.Source).ToListAsync();
        Assert.Equal(new[] { "Opening", "StockEntry" }, sources);

        // Transfer S1 -> S2 (owner), then a sale at S2 takes stock from S2.
        var toB = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
            .Handle(Move(StockLocationKind.Shop, s.ShopA, StockLocationKind.Shop, s.ShopB, s.VariantId, 4m, "w2-trf-fixed-key-1"), default);
        Assert.True(toB.IsSuccess, toB.Error);
        Assert.StartsWith("TRF/", toB.Data!.TransferNumber);

        var shift = await new OpenShift_Handler(db, s.Tenant, s.Owner, new NoAudit())
            .Handle(new OpenShift_Command { OpeningFloat = 500m, ShopId = s.ShopB, CounterId = s.CounterB }, default);
        Assert.True(shift.IsSuccess, shift.Error);
        var sale = await new CompleteSale_Handler(db, s.Tenant, s.Owner, new InvoiceNumberGenerator(db, s.Tenant),
                new AuditLogService(db, s.Tenant, s.Owner, new HttpContextAccessor()), new StoreCreditService(db))
            .Handle(new CompleteSale_Command
            {
                Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = s.VariantId, Quantity = 1m } },
                Payments = new List<CompleteSalePaymentInput>
                {
                    new() { PaymentMode = PaymentMode.UPI, Amount = 250m, ReferenceNumber = "UPI-PLACE-1", Operator = "Demo cashier" },
                },
            }, default);
        Assert.True(sale.IsSuccess, sale.Error);
        db.ChangeTracker.Clear();
        Assert.Equal(11m, await AtAsync(db, s, StockLocationKind.Shop, s.ShopA));
        Assert.Equal(3m, await AtAsync(db, s, StockLocationKind.Shop, s.ShopB));
        await AssertBalancedAsync(db, s);

        // S1 -> godown; then more than the godown has cannot leave it.
        var toG = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
            .Handle(Move(StockLocationKind.Shop, s.ShopA, StockLocationKind.Godown, s.GodownA, s.VariantId, 5m), default);
        Assert.True(toG.IsSuccess, toG.Error);
        var tooMuch = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
            .Handle(Move(StockLocationKind.Godown, s.GodownA, StockLocationKind.Shop, s.ShopB, s.VariantId, 6m), default);
        Assert.Equal(StockPlaceErrors.NotEnough, tooMuch.Code);

        // ManageStock is needed in both shops: the S2 manager cannot move stock out of S1.
        var forbidden = await new PostStockTransfer_Handler(db, s.Tenant, s.ManagerB)
            .Handle(Move(StockLocationKind.Shop, s.ShopA, StockLocationKind.Shop, s.ShopB, s.VariantId, 1m), default);
        Assert.Equal(StockPlaceErrors.Forbidden, forbidden.Code);

        // The same key and request replays the first transfer; nothing moves again.
        var replay = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
            .Handle(Move(StockLocationKind.Shop, s.ShopA, StockLocationKind.Shop, s.ShopB, s.VariantId, 4m, "w2-trf-fixed-key-1"), default);
        Assert.True(replay.IsSuccess && replay.Data!.IsReplay, replay.Error);
        Assert.Equal(toB.Data.TransferNumber, replay.Data.TransferNumber);
        var otherRequest = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
            .Handle(Move(StockLocationKind.Shop, s.ShopA, StockLocationKind.Shop, s.ShopB, s.VariantId, 2m, "w2-trf-fixed-key-1"), default);
        Assert.Equal(StockPlaceErrors.KeyConflict, otherRequest.Code);

        db.ChangeTracker.Clear();
        Assert.Equal(6m, await AtAsync(db, s, StockLocationKind.Shop, s.ShopA));
        Assert.Equal(5m, await AtAsync(db, s, StockLocationKind.Godown, s.GodownA));
        Assert.Equal(3m, await AtAsync(db, s, StockLocationKind.Shop, s.ShopB));
        await AssertBalancedAsync(db, s);

        var list = await new ListStockTransfers_Handler(db, s.Tenant, s.Owner).Handle(new ListStockTransfers_Query(), default);
        Assert.Equal(2, list.Data!.TotalCount);
        Assert.Contains(list.Data.Items, t => t.ToLabel.StartsWith("G1 – Back godown"));
    }

    [PostgreSqlC1Fact]
    public async Task Two_transfers_at_once_never_take_more_than_the_place_has()
    {
        var options = Options();
        var s = await SeedAsync(options, "w2-place-race");   // S1 has 15

        async Task<string?> MoveAsync()
        {
            await using var db = new BoutiqueDbContext(options, s.Tenant);
            var r = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
                .Handle(Move(StockLocationKind.Shop, s.ShopA, StockLocationKind.Godown, s.GodownA, s.VariantId, 9m), default);
            return r.IsSuccess ? null : r.Code;
        }

        var results = await Task.WhenAll(MoveAsync(), MoveAsync());
        Assert.Equal(1, results.Count(r => r is null));
        Assert.Equal(StockPlaceErrors.NotEnough, results.Single(r => r is not null));

        await using var check = new BoutiqueDbContext(options, s.Tenant);
        Assert.Equal(6m, await AtAsync(check, s, StockLocationKind.Shop, s.ShopA));
        Assert.Equal(9m, await AtAsync(check, s, StockLocationKind.Godown, s.GodownA));
        await AssertBalancedAsync(check, s);
    }
}
