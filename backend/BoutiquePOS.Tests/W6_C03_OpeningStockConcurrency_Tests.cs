using BoutiquePOS.Application.Features.OpeningData;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W6-C03 (W6 review, W6-01 / NR-23 / NR-24): opening stock is planned (eligibility: no other stock history) before
// the item's stock row is locked for posting. Qualified here:
//   1. a movement saved between the plan and the posting makes the posting refuse (checked again under the lock),
//      so no opening is put on top of other history and the stock quantity and value stay consistent;
//   2. while an opening posting holds the item, another posting that would create the item's stock row waits for
//      it (it cannot slip in before the opening commits).
// All data is SYNTHETIC.
public class W6_C03_OpeningStockConcurrency_Tests
{
    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static async Task<(TenantContext Tenant, Guid OwnerId, Guid VariantId, string Sku)> Seed(DbContextOptions<BoutiqueDbContext> options)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w6-c03-" + tid.ToString("N")[..8]);
        var sfx = tid.ToString("N")[..6].ToUpperInvariant();
        var ownerId = Guid.NewGuid();
        await using var seed = new BoutiqueDbContext(options, tenant);
        seed.Users.Add(new User { Id = ownerId, TenantId = tid, Email = $"{ownerId:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Paints " + sfx };
        seed.LegalEntities.Add(entity);
        seed.Shops.Add(new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Synthetic main shop" });
        var category = new Category { TenantId = tid, Name = "Synthetic paints " + sfx, IsActive = true };
        seed.Categories.Add(category);
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic C03 " + sfx, ProductCode = "SYN-C03-" + sfx, GstRate = 18m, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SYN-C03-" + sfx, CostPrice = 50m, SellingPrice = 100m, IsActive = true };
        seed.Products.Add(product);
        seed.ProductVariants.Add(variant);
        await seed.SaveChangesAsync();
        return (tenant, ownerId, variant.Id, variant.Sku);
    }

    private static List<OpeningRowInput> OneRow(string sku) => new()
    {
        new() { RowNumber = 1, Sku = sku, Quantity = 10m, UnitCost = 60m, AsOfDate = new DateOnly(2026, 12, 1) },
    };

    [PostgreSqlC1Fact]
    public async Task A_movement_saved_after_the_plan_makes_the_opening_posting_refuse_and_nothing_is_added()
    {
        var options = Options();
        var (tenant, ownerId, variantId, sku) = await Seed(options);
        var tid = tenant.TenantId;
        var rows = OneRow(sku);

        await using var db = new BoutiqueDbContext(options, tenant);
        var plan = await OpeningRules.PlanAsync(db, tid, OpeningImportKinds.OpeningStock, rows, default);
        Assert.Equal(OpeningRowStatus.New, plan.Response.Rows.Single().Status);   // eligible when planned

        // Another posting (here a stock entry) is saved after the plan and before the opening posting.
        await using (var other = new BoutiqueDbContext(options, tenant))
        {
            other.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variantId, QuantityOnHand = 3m, AverageCost = 50m, TotalCostValue = 150m, LastUpdatedAt = DateTime.UtcNow });
            other.InventoryLedger.Add(new InventoryLedger { TenantId = tid, ProductVariantId = variantId, MovementType = MovementType.StockEntry, ReferenceId = Guid.NewGuid(), QuantityBefore = 0m, QuantityChange = 3m, QuantityAfter = 3m, UnitCost = 50m, Reason = "Stock entry", CreatedByUserId = ownerId, OccurredAt = DateTime.UtcNow });
            await other.SaveChangesAsync();
        }

        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var error = await OpeningStockRules.PostAsync(db, tid, ownerId, rows[0], plan.StockTargets[1], "Opening data import synthetic", default);
            Assert.NotNull(error);
            Assert.Contains("other stock movements", error);
            await tx.RollbackAsync();
        }

        db.ChangeTracker.Clear();
        var stock = await db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == variantId);
        Assert.Equal(3m, stock.QuantityOnHand);                      // only the stock entry
        Assert.Equal(150m, stock.TotalCostValue);
        Assert.False(await db.InventoryLedger.AnyAsync(l => l.ProductVariantId == variantId && l.Reason.StartsWith(OpeningStockRules.ReasonPrefix)));

        // Through the import itself: the plan made inside the import now finds the movement - a conflict, nothing imported.
        var preview = await new OpeningPreview_Handler(db, tenant, new TestOwner(ownerId)).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.OpeningStock, Rows = rows }, default);
        Assert.Equal(OpeningRowStatus.Conflict, preview.Data!.Rows.Single().Status);
    }

    [PostgreSqlC1Fact]
    public async Task While_an_opening_posting_holds_the_item_another_posting_creating_its_stock_row_waits()
    {
        var options = Options();
        var (tenant, ownerId, variantId, sku) = await Seed(options);
        var tid = tenant.TenantId;
        var rows = OneRow(sku);

        await using var db = new BoutiqueDbContext(options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var plan = await OpeningRules.PlanAsync(db, tid, OpeningImportKinds.OpeningStock, rows, default);
        var error = await OpeningStockRules.PostAsync(db, tid, ownerId, rows[0], plan.StockTargets[1], "Opening data import synthetic", default);
        Assert.Null(error);   // posted, not yet committed

        // A second connection tries to create the same item's stock row (as a first receipt or entry would): it must wait
        // for the opening's transaction. With a short lock timeout it gives up instead of slipping in.
        await using (var other = new BoutiqueDbContext(options, tenant))
        {
            await using var otherTx = await other.Database.BeginTransactionAsync();
            await other.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '700ms'");
            other.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variantId, QuantityOnHand = 3m, AverageCost = 50m, TotalCostValue = 150m, LastUpdatedAt = DateTime.UtcNow });
            // The retrying execution strategy wraps a lock timeout (a transient error) in InvalidOperationException,
            // so look for the database error anywhere in the chain.
            var blocked = await Assert.ThrowsAnyAsync<Exception>(() => other.SaveChangesAsync());
            PostgresException? pg = null;
            for (Exception? e = blocked; e is not null && pg is null; e = e.InnerException) pg = e as PostgresException;
            Assert.Equal("55P03", pg?.SqlState);   // lock_not_available: it waited
            await otherTx.RollbackAsync();
        }

        await tx.CommitAsync();
        db.ChangeTracker.Clear();
        var stock = await db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == variantId);
        Assert.Equal(10m, stock.QuantityOnHand);
        Assert.Equal(600m, stock.TotalCostValue);
        Assert.Equal(1, await db.InventoryLedger.CountAsync(l => l.ProductVariantId == variantId));
    }

    private sealed class TestOwner : BoutiquePOS.Domain.Interfaces.ICurrentUserContext
    {
        public TestOwner(Guid id) { UserId = id; }
        public Guid UserId { get; }
        public string Role => nameof(UserRole.BoutiqueOwner);
    }
}
