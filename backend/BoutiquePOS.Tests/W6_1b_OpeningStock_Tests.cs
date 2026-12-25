using BoutiquePOS.Application.Features.OpeningData;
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

// W6-1b (W6-01; NR-23, NR-24): opening stock by place, with value, through the opening data import.
//   - the preview checks each row and totals the stock value per legal entity of the place; nothing is saved;
//   - the import adds the stock at exactly the named shop or godown and averages the unit cost in;
//   - an item that already has other stock movements is a conflict (a stock count corrects saved stock);
//   - the same file again adds nothing; a changed quantity for the same item and place is a conflict.
// All names, numbers and amounts are SYNTHETIC.
public class W6_1b_OpeningStock_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    [PostgreSqlC1Fact]
    public async Task Opening_stock_lands_at_each_place_with_its_value_and_is_not_added_twice()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w6-1b-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var sfx = tid.ToString("N")[..6].ToUpperInvariant();
        Guid entityA, entityB, shopA, shopB, godownA, v1, v2, v3;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            seed.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"{owner.UserId:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
            var ea = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
            var eb = new LegalEntity { TenantId = tid, Name = "Synthetic Paints B Traders" };
            var a = new Shop { TenantId = tid, LegalEntityId = ea.Id, Code = "S1", Name = "Synthetic main shop" };   // main shop
            var b = new Shop { TenantId = tid, LegalEntityId = eb.Id, Code = "S2", Name = "Synthetic second shop" };
            var g = new Godown { TenantId = tid, ShopId = a.Id, Code = "G1", Name = "Synthetic godown" };
            seed.LegalEntities.AddRange(ea, eb);
            seed.Shops.AddRange(a, b);
            seed.Godowns.Add(g);
            var category = new Category { TenantId = tid, Name = "Synthetic paints " + sfx, IsActive = true };
            seed.Categories.Add(category);
            ProductVariant Item(string code)
            {
                var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic " + code, ProductCode = $"SYN-{code}-{sfx}", GstRate = 18m, IsActive = true };
                var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = $"SYN-{code}-{sfx}", CostPrice = 50m, SellingPrice = 100m, IsActive = true };
                seed.Products.Add(product);
                seed.ProductVariants.Add(variant);
                return variant;
            }
            var i1 = Item("ONE");
            var i2 = Item("TWO");
            var i3 = Item("OLD");
            // Item 3 already has stock from an earlier entry: opening stock may not be added on top.
            seed.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = i3.Id, QuantityOnHand = 5m, AverageCost = 50m, TotalCostValue = 250m, LastUpdatedAt = DateTime.UtcNow });
            seed.InventoryLedger.Add(new InventoryLedger { TenantId = tid, ProductVariantId = i3.Id, MovementType = MovementType.StockEntry, ReferenceId = Guid.NewGuid(), QuantityBefore = 0m, QuantityChange = 5m, QuantityAfter = 5m, Reason = "Stock entry", CreatedByUserId = owner.UserId, OccurredAt = DateTime.UtcNow });
            await seed.SaveChangesAsync();
            (entityA, entityB, shopA, shopB, godownA, v1, v2, v3) = (ea.Id, eb.Id, a.Id, b.Id, g.Id, i1.Id, i2.Id, i3.Id);
        }

        await using var db = new BoutiqueDbContext(options, tenant);
        var asOf = new DateOnly(2026, 12, 1);
        var rows = new List<OpeningRowInput>
        {
            new() { RowNumber = 1, Sku = $"syn-one-{sfx}", Quantity = 10m, UnitCost = 60m, AsOfDate = asOf },                           // main shop S1
            new() { RowNumber = 2, Sku = $"SYN-ONE-{sfx}", ShopCode = "S1", GodownCode = "g1", Quantity = 4m, UnitCost = 66m, AsOfDate = asOf },
            new() { RowNumber = 3, Sku = $"SYN-TWO-{sfx}", ShopCode = "S2", Quantity = 2.5m, UnitCost = 100m, AsOfDate = asOf },        // entity B
            new() { RowNumber = 4, Sku = $"SYN-ONE-{sfx}", ShopCode = "S1", Quantity = 1m, UnitCost = 1m, AsOfDate = asOf },            // same item + place again
            new() { RowNumber = 5, Sku = $"SYN-OLD-{sfx}", Quantity = 1m, UnitCost = 1m, AsOfDate = asOf },                             // already has stock
            new() { RowNumber = 6, Sku = "SYN-NOPE", Quantity = 1m, UnitCost = 1m, AsOfDate = asOf },                                   // unknown item
            new() { RowNumber = 7, Sku = $"SYN-TWO-{sfx}", ShopCode = "S2", GodownCode = "ZZ", Quantity = 1m, UnitCost = 1m, AsOfDate = asOf },   // unknown godown
            new() { RowNumber = 8, Sku = $"SYN-TWO-{sfx}", ShopCode = "S1", Quantity = 0m, UnitCost = 1m, AsOfDate = asOf },            // no quantity
        };

        var preview = await new OpeningPreview_Handler(db, tenant, owner).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.OpeningStock, Rows = rows }, default);
        Assert.True(preview.IsSuccess, preview.Error);
        var p = preview.Data!;
        Assert.Equal(new[] { "New", "New", "New", "DuplicateInFile", "Conflict", "Invalid", "Invalid", "Invalid" }, p.Rows.Select(r => r.Status).ToArray());
        Assert.Equal(864m, p.EntityTotals.Single(t => t.LegalEntityId == entityA).NewAmount);   // 10 x 60 + 4 x 66
        Assert.Equal(250m, p.EntityTotals.Single(t => t.LegalEntityId == entityB).NewAmount);   // 2.5 x 100
        Assert.False(await db.InventoryStocks.AnyAsync(s => s.ProductVariantId == v1));         // a preview saves nothing

        var import = await new OpeningImport_Handler(db, tenant, owner, new NoAudit()).Handle(new OpeningImport_Command
            { Kind = OpeningImportKinds.OpeningStock, BatchHash = p.BatchHash, FileName = "stock.csv", Rows = rows, OperationKey = "w61b-stock-" + sfx }, default);
        Assert.True(import.IsSuccess, import.Error);
        Assert.Equal(3, import.Data!.ImportedRows);
        Assert.Equal(5, import.Data.RejectedRows);

        db.ChangeTracker.Clear();
        var s1 = await db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == v1);
        Assert.Equal(14m, s1.QuantityOnHand);
        Assert.Equal(864m, s1.TotalCostValue);
        Assert.Equal(864m / 14m, s1.AverageCost!.Value, 4);
        var places1 = await db.LocationStocks.AsNoTracking().Where(l => l.ProductVariantId == v1).ToListAsync();
        Assert.Equal(10m, places1.Single(l => l.LocationKind == StockLocationKind.Shop && l.LocationId == shopA).QuantityOnHand);
        Assert.Equal(4m, places1.Single(l => l.LocationKind == StockLocationKind.Godown && l.LocationId == godownA).QuantityOnHand);
        Assert.Equal(14m, places1.Sum(l => l.QuantityOnHand));
        var places2 = await db.LocationStocks.AsNoTracking().Where(l => l.ProductVariantId == v2).ToListAsync();
        Assert.Equal(2.5m, places2.Single(l => l.LocationId == shopB).QuantityOnHand);
        Assert.Equal(2.5m, places2.Sum(l => l.QuantityOnHand));
        Assert.Equal(5m, (await db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == v3)).QuantityOnHand);   // untouched

        // The same file again with a new key adds nothing; a changed quantity is a conflict.
        var again = await new OpeningImport_Handler(db, tenant, owner, new NoAudit()).Handle(new OpeningImport_Command
            { Kind = OpeningImportKinds.OpeningStock, BatchHash = p.BatchHash, FileName = "stock.csv", Rows = rows, OperationKey = "w61b-stock2-" + sfx }, default);
        Assert.True(again.IsSuccess, again.Error);
        Assert.Equal(0, again.Data!.ImportedRows);
        Assert.Equal(3, again.Data.AlreadyImportedRows);
        Assert.Equal(1114m, again.Data.EntityTotals.Sum(t => t.AlreadyImportedAmount));
        db.ChangeTracker.Clear();
        Assert.Equal(14m, (await db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == v1)).QuantityOnHand);
        rows[0].Quantity = 12m;
        var changed = await new OpeningPreview_Handler(db, tenant, owner).Handle(new OpeningPreview_Query { Kind = OpeningImportKinds.OpeningStock, Rows = rows }, default);
        Assert.Equal(OpeningRowStatus.Conflict, changed.Data!.Rows[0].Status);
    }
}
