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

// GAP-W7-004 (DEC-01): stock transfers between shops of different legal entities (different GSTINs)
// are refused by the server until the customer's CA decides the document and tax for them.
// Transfers inside one legal entity (shop to shop, shop to godown) keep working.
// Data is committed under fresh tenants.
public class W7_CrossEntityTransfer_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    // Entity A (GSTIN 32AAAAA0000A1Z5): shops S1 and S2, godown G1 of S1.
    // Entity B (GSTIN 32BBBBB0000B1Z5): shop S3 and its godown G3.
    // One item with 15 at S1 (the default place: first shop by code).
    private sealed record Seeded(TenantContext Tenant, As Owner, Guid S1, Guid S2, Guid G1, Guid S3, Guid G3, Guid VariantId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w7-xent-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");

        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var entityA = new LegalEntity { TenantId = tid, Name = "Demo Paints Pvt Ltd", Gstin = "32AAAAA0000A1Z5" };
        var entityB = new LegalEntity { TenantId = tid, Name = "Demo Colours LLP", Gstin = "32BBBBB0000B1Z5" };
        var s1 = new Shop { TenantId = tid, LegalEntityId = entityA.Id, Code = "S1", Name = "Main shop" };
        var s2 = new Shop { TenantId = tid, LegalEntityId = entityA.Id, Code = "S2", Name = "Town shop" };
        var s3 = new Shop { TenantId = tid, LegalEntityId = entityB.Id, Code = "S3", Name = "Other entity shop" };
        var g1 = new Godown { TenantId = tid, ShopId = s1.Id, Code = "G1", Name = "Back godown" };
        var g3 = new Godown { TenantId = tid, ShopId = s3.Id, Code = "G3", Name = "Other entity godown" };
        db.LegalEntities.AddRange(entityA, entityB);
        db.Shops.AddRange(s1, s2, s3);
        db.Godowns.AddRange(g1, g3);

        var category = new Category { TenantId = tid, Name = "Putty" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Wall putty", ProductCode = "PUT", HsnCode = "3214", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "PUT-1KG", CostPrice = 150m, SellingPrice = 250m, IsActive = true };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 15m, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        return new Seeded(tenant, owner, s1.Id, s2.Id, g1.Id, s3.Id, g3.Id, variant.Id);
    }

    private static PostStockTransfer_Command Move(StockLocationKind fromKind, Guid from, StockLocationKind toKind, Guid to, Guid variantId, decimal qty, string? key = null) => new()
    {
        OperationKey = key ?? "w7-xent-" + Guid.NewGuid().ToString("N")[..12],
        FromKind = fromKind, FromLocationId = from, ToKind = toKind, ToLocationId = to,
        Lines = new List<StockTransferLineInput> { new() { ProductVariantId = variantId, Quantity = qty } },
    };

    private static async Task<decimal> AtAsync(BoutiqueDbContext db, Seeded s, StockLocationKind kind, Guid id)
    {
        var r = await new GetStockAtPlace_Handler(db, s.Tenant, s.Owner).Handle(new GetStockAtPlace_Query { Kind = kind, LocationId = id }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!.Items.Single(i => i.ProductVariantId == s.VariantId).QuantityHere;
    }

    [PostgreSqlC1Fact]
    public async Task Transfer_between_legal_entities_is_refused_and_moves_nothing()
    {
        var options = Options();
        var s = await SeedAsync(options);
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var handler = new PostStockTransfer_Handler(db, s.Tenant, s.Owner);
        var key = "w7-xent-refused-" + Guid.NewGuid().ToString("N")[..8];

        // Shop to shop, godown to shop, shop to godown, godown to godown: every pair that crosses entities.
        var shopToShop = await handler.Handle(Move(StockLocationKind.Shop, s.S1, StockLocationKind.Shop, s.S3, s.VariantId, 2m, key), default);
        var godownToShop = await handler.Handle(Move(StockLocationKind.Godown, s.G1, StockLocationKind.Shop, s.S3, s.VariantId, 1m), default);
        var shopToGodown = await handler.Handle(Move(StockLocationKind.Shop, s.S2, StockLocationKind.Godown, s.G3, s.VariantId, 1m), default);
        var back = await handler.Handle(Move(StockLocationKind.Shop, s.S3, StockLocationKind.Shop, s.S1, s.VariantId, 1m), default);

        foreach (var r in new[] { shopToShop, godownToShop, shopToGodown, back })
        {
            Assert.False(r.IsSuccess);
            Assert.Equal(StockPlaceErrors.CrossEntity, r.Code);
            Assert.Contains("DEC-01", r.Error);
        }

        // Nothing was written: no transfer, no stock rows moved, and the key was not used up.
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.StockTransfers.AsNoTracking().CountAsync());
        Assert.False(await db.PostedOperations.AsNoTracking().AnyAsync(o => o.OperationKey == key));
        Assert.Equal(0, await db.LocationStocks.AsNoTracking().CountAsync(l => l.LocationId == s.S3 || l.LocationId == s.G3));
        Assert.Equal(15m, await db.InventoryStocks.AsNoTracking().Where(i => i.ProductVariantId == s.VariantId).SumAsync(i => i.QuantityOnHand));
    }

    [PostgreSqlC1Fact]
    public async Task Transfers_inside_one_legal_entity_still_work()
    {
        var options = Options();
        var s = await SeedAsync(options);
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        var toS2 = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
            .Handle(Move(StockLocationKind.Shop, s.S1, StockLocationKind.Shop, s.S2, s.VariantId, 4m), default);
        Assert.True(toS2.IsSuccess, toS2.Error);
        var toG1 = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
            .Handle(Move(StockLocationKind.Shop, s.S1, StockLocationKind.Godown, s.G1, s.VariantId, 5m), default);
        Assert.True(toG1.IsSuccess, toG1.Error);

        db.ChangeTracker.Clear();
        Assert.Equal(6m, await AtAsync(db, s, StockLocationKind.Shop, s.S1));
        Assert.Equal(4m, await AtAsync(db, s, StockLocationKind.Shop, s.S2));
        Assert.Equal(5m, await AtAsync(db, s, StockLocationKind.Godown, s.G1));
        Assert.Equal(2, await db.StockTransfers.AsNoTracking().CountAsync());
    }

    [PostgreSqlC1Fact]
    public async Task Same_entity_transfer_after_a_refused_one_uses_the_same_key_normally()
    {
        // A refusal does not claim the Idempotency-Key, so a corrected request with the same key is posted, not refused as a key conflict.
        var options = Options();
        var s = await SeedAsync(options);
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var key = "w7-xent-retry-" + Guid.NewGuid().ToString("N")[..8];

        var refused = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
            .Handle(Move(StockLocationKind.Shop, s.S1, StockLocationKind.Shop, s.S3, s.VariantId, 3m, key), default);
        Assert.Equal(StockPlaceErrors.CrossEntity, refused.Code);

        var corrected = await new PostStockTransfer_Handler(db, s.Tenant, s.Owner)
            .Handle(Move(StockLocationKind.Shop, s.S1, StockLocationKind.Shop, s.S2, s.VariantId, 3m, key), default);
        Assert.True(corrected.IsSuccess, corrected.Error);
        Assert.False(corrected.Data!.IsReplay);
    }
}
