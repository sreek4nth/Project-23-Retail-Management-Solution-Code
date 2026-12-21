using BoutiquePOS.Application.Features.Inventory.StockPlaces;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W2 slice 8c (NR-14, NR-15; check W2-03): a count changes nothing until a manager approves it;
// the counter cannot approve their own count (owner can); approval adjusts the counted place and
// the business stock with the adjustment cost rules; a count is decided once, also when two
// managers approve at the same moment; a rejected count changes nothing; minimum stock per place
// gives the reorder list. Data is committed under fresh synthetic tenants.
public class W2_StockCount_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, As Counter, As Approver, Guid Shop, Guid Godown, Guid VariantId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // Shop S1 with godown G1; item with business stock 10 at average cost 100; 4 moved to G1.
    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var counter = new As(Guid.NewGuid(), "StoreManager");
        var approver = new As(Guid.NewGuid(), "StoreManager");

        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.AddRange(
            new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true },
            new User { Id = counter.UserId, TenantId = tid, Email = $"counter-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Counter", Role = UserRole.StoreManager, IsActive = true },
            new User { Id = approver.UserId, TenantId = tid, Email = $"approver-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Approver", Role = UserRole.StoreManager, IsActive = true });
        var entity = new LegalEntity { TenantId = tid, Name = "Demo Paints Pvt Ltd" };
        var shop = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Main shop" };
        var godown = new Godown { TenantId = tid, ShopId = shop.Id, Code = "G1", Name = "Back godown" };
        db.LegalEntities.Add(entity);
        db.Shops.Add(shop);
        db.Godowns.Add(godown);
        foreach (var u in new[] { counter, approver })
            db.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = u.UserId, ShopId = shop.Id, Capability = ShopCapability.ManageStock, GrantedByUserId = owner.UserId });
        var category = new Category { TenantId = tid, Name = "Putty" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Wall putty", ProductCode = "PUT", HsnCode = "3214", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "PUT-1KG", CostPrice = 100m, SellingPrice = 250m, IsActive = true };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m, AverageCost = 100m, TotalCostValue = 1000m, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var moved = await new PostStockTransfer_Handler(db, tenant, owner).Handle(new PostStockTransfer_Command
        {
            OperationKey = "w2-cnt-" + Guid.NewGuid().ToString("N")[..12],
            FromKind = StockLocationKind.Shop, FromLocationId = shop.Id, ToKind = StockLocationKind.Godown, ToLocationId = godown.Id,
            Lines = new List<StockTransferLineInput> { new() { ProductVariantId = variant.Id, Quantity = 4m } },
        }, default);
        Assert.True(moved.IsSuccess, moved.Error);
        return new Seeded(tenant, owner, counter, approver, shop.Id, godown.Id, variant.Id);
    }

    private static SubmitStockCount_Command Count(StockLocationKind kind, Guid place, Guid variantId, decimal counted) => new()
    {
        Kind = kind, LocationId = place,
        Lines = new List<StockCountLineInput> { new() { ProductVariantId = variantId, CountedQuantity = counted } },
    };

    private static async Task<decimal> PlaceAsync(BoutiqueDbContext db, Guid variantId, StockLocationKind kind, Guid id) =>
        await db.LocationStocks.AsNoTracking().Where(l => l.ProductVariantId == variantId && l.LocationKind == kind && l.LocationId == id)
            .Select(l => l.QuantityOnHand).SingleAsync();

    [PostgreSqlC1Fact]
    public async Task Count_changes_stock_only_after_another_person_approves()
    {
        var options = Options();
        var s = await SeedAsync(options, "w2-count");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        // Godown counted 3 (system 4): nothing changes yet.
        var loss = await new SubmitStockCount_Handler(db, s.Tenant, s.Counter).Handle(Count(StockLocationKind.Godown, s.Godown, s.VariantId, 3m), default);
        Assert.True(loss.IsSuccess, loss.Error);
        Assert.StartsWith("CNT/", loss.Data!.CountNumber);
        Assert.Equal((4m, 3m, -1m), (loss.Data.Lines[0].SystemQuantity, loss.Data.Lines[0].CountedQuantity, loss.Data.Lines[0].Difference));
        Assert.Equal(4m, await PlaceAsync(db, s.VariantId, StockLocationKind.Godown, s.Godown));

        // The counter cannot approve it; another manager can, once.
        var self = await new DecideStockCount_Handler(db, s.Tenant, s.Counter).Handle(new DecideStockCount_Command { StockCountId = loss.Data.StockCountId, Approve = true }, default);
        Assert.Equal(StockCountErrors.SelfApproval, self.Code);
        db.ChangeTracker.Clear();
        var approved = await new DecideStockCount_Handler(db, s.Tenant, s.Approver).Handle(new DecideStockCount_Command { StockCountId = loss.Data.StockCountId, Approve = true }, default);
        Assert.True(approved.IsSuccess, approved.Error);
        Assert.Equal(StockCountStatus.Approved, approved.Data!.Status);
        db.ChangeTracker.Clear();
        var twice = await new DecideStockCount_Handler(db, s.Tenant, s.Owner).Handle(new DecideStockCount_Command { StockCountId = loss.Data.StockCountId, Approve = true }, default);
        Assert.Equal(StockCountErrors.Decided, twice.Code);

        db.ChangeTracker.Clear();
        Assert.Equal(3m, await PlaceAsync(db, s.VariantId, StockLocationKind.Godown, s.Godown));
        Assert.Equal(6m, await PlaceAsync(db, s.VariantId, StockLocationKind.Shop, s.Shop));
        var stock = await db.InventoryStocks.AsNoTracking().SingleAsync(i => i.ProductVariantId == s.VariantId);
        Assert.Equal((9m, 900m), (stock.QuantityOnHand, stock.TotalCostValue!.Value));
        var ledger = await db.InventoryLedger.AsNoTracking().SingleAsync(l => l.ProductVariantId == s.VariantId && l.MovementType == MovementType.Adjustment);
        Assert.Equal((-1m, -100m), (ledger.QuantityChange, ledger.CostDelta!.Value));

        // A rejected count changes nothing; an approved gain is added at the average cost.
        var gain = await new SubmitStockCount_Handler(db, s.Tenant, s.Counter).Handle(Count(StockLocationKind.Shop, s.Shop, s.VariantId, 8m), default);
        Assert.True(gain.IsSuccess, gain.Error);
        db.ChangeTracker.Clear();
        var rejected = await new DecideStockCount_Handler(db, s.Tenant, s.Approver).Handle(new DecideStockCount_Command { StockCountId = gain.Data!.StockCountId, Approve = false, Note = "Recount" }, default);
        Assert.Equal(StockCountStatus.Rejected, rejected.Data!.Status);
        db.ChangeTracker.Clear();
        Assert.Equal(6m, await PlaceAsync(db, s.VariantId, StockLocationKind.Shop, s.Shop));

        var gain2 = await new SubmitStockCount_Handler(db, s.Tenant, s.Counter).Handle(Count(StockLocationKind.Shop, s.Shop, s.VariantId, 8m), default);
        db.ChangeTracker.Clear();
        var byOwner = await new DecideStockCount_Handler(db, s.Tenant, s.Owner).Handle(new DecideStockCount_Command { StockCountId = gain2.Data!.StockCountId, Approve = true }, default);
        Assert.True(byOwner.IsSuccess, byOwner.Error);
        db.ChangeTracker.Clear();
        Assert.Equal(8m, await PlaceAsync(db, s.VariantId, StockLocationKind.Shop, s.Shop));
        stock = await db.InventoryStocks.AsNoTracking().SingleAsync(i => i.ProductVariantId == s.VariantId);
        Assert.Equal((11m, 1100m, 100m), (stock.QuantityOnHand, stock.TotalCostValue!.Value, stock.AverageCost!.Value));
        Assert.Equal(2m, await db.StockCostLayers.AsNoTracking().Where(l => l.ProductVariantId == s.VariantId).SumAsync(l => l.RemainingQuantity));
        Assert.Equal(11m, await db.LocationStocks.AsNoTracking().Where(l => l.ProductVariantId == s.VariantId).SumAsync(l => l.QuantityOnHand));

        // Minimum stock at the godown: 5 wanted, 3 there -> short by 2 on the reorder list.
        var set = await new SetPlaceMinimum_Handler(db, s.Tenant, s.Counter).Handle(new SetPlaceMinimum_Command
        {
            Kind = StockLocationKind.Godown, LocationId = s.Godown, ProductVariantId = s.VariantId, MinimumQuantity = 5m,
        }, default);
        Assert.True(set.IsSuccess, set.Error);
        var reorder = await new GetPlaceMinimums_Handler(db, s.Tenant, s.Owner).Handle(new GetPlaceMinimums_Query
        {
            Kind = StockLocationKind.Godown, LocationId = s.Godown, BelowOnly = true,
        }, default);
        var row = Assert.Single(reorder.Data!);
        Assert.Equal((5m, 3m, 2m), (row.MinimumQuantity, row.QuantityHere, row.ShortBy));
    }

    [PostgreSqlC1Fact]
    public async Task Two_approvals_at_once_apply_the_count_once()
    {
        var options = Options();
        var s = await SeedAsync(options, "w2-count-race");
        Guid countId;
        await using (var db = new BoutiqueDbContext(options, s.Tenant))
        {
            var c = await new SubmitStockCount_Handler(db, s.Tenant, s.Counter).Handle(Count(StockLocationKind.Godown, s.Godown, s.VariantId, 1m), default);
            Assert.True(c.IsSuccess, c.Error);
            countId = c.Data!.StockCountId;
        }

        async Task<string?> ApproveAsync(As who)
        {
            await using var db = new BoutiqueDbContext(options, s.Tenant);
            var r = await new DecideStockCount_Handler(db, s.Tenant, who).Handle(new DecideStockCount_Command { StockCountId = countId, Approve = true }, default);
            return r.IsSuccess ? null : r.Code;
        }

        var results = await Task.WhenAll(ApproveAsync(s.Approver), ApproveAsync(s.Owner));
        Assert.Equal(1, results.Count(r => r is null));
        Assert.Equal(StockCountErrors.Decided, results.Single(r => r is not null));

        await using var check = new BoutiqueDbContext(options, s.Tenant);
        Assert.Equal(1m, await PlaceAsync(check, s.VariantId, StockLocationKind.Godown, s.Godown));
        Assert.Equal(7m, (await check.InventoryStocks.AsNoTracking().SingleAsync(i => i.ProductVariantId == s.VariantId)).QuantityOnHand);
    }
}
