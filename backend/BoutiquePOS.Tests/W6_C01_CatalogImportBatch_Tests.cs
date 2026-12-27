using System.Diagnostics;
using BoutiquePOS.Application.Features.Catalog.Import;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace BoutiquePOS.Tests;

// W6-C01 (W6 review; GAP-W6-005): the catalog import now saves each row in one round trip and stops tracking the rows
// already saved, so a save no longer scans every earlier row (the cost grew with the square of the batch size).
// This regression keeps the import's results identical at batch size: products shared by several variants, barcodes,
// stock with its ledger row and its place, and a replay that adds nothing. The time is written to the test output
// (no target is applied; targets are not approved). All data is SYNTHETIC.
public class W6_C01_CatalogImportBatch_Tests
{
    private readonly ITestOutputHelper _out;
    public W6_C01_CatalogImportBatch_Tests(ITestOutputHelper output) => _out = output;

    private sealed class Owner : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    [PostgreSqlC1Fact]
    public async Task A_batch_of_400_rows_imports_exactly_once_with_stock_ledger_and_places()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var tid = Guid.NewGuid();
        var sfx = tid.ToString("N")[..6].ToUpperInvariant();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w6-c01-" + sfx.ToLowerInvariant());
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;

        Guid shopId;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Paints " + sfx };
            var shop = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Synthetic main shop" };
            seed.LegalEntities.Add(entity);
            seed.Shops.Add(shop);
            seed.Categories.Add(new Category { TenantId = tid, Name = "Synthetic Cat " + sfx });
            seed.Brands.Add(new Brand { TenantId = tid, Name = "Synthetic Brand " + sfx });
            await seed.SaveChangesAsync();
            shopId = shop.Id;
        }

        // 200 products x 2 variants; every 2nd row has stock, every 3rd row a barcode.
        var rows = Enumerable.Range(1, 400).Select(i => new ImportRowInput
        {
            RowNumber = i, ProductCode = $"SYNC01-{sfx}-P{(i + 1) / 2:D3}", ProductName = $"Synthetic C01 {(i + 1) / 2:D3}",
            CategoryName = "Synthetic Cat " + sfx, BrandName = "Synthetic Brand " + sfx, HsnCode = "3209", GstRate = 18m, TaxInclusive = true,
            Sku = $"SYNC01-{sfx}-{i:D4}", Size = i % 2 == 0 ? "4L" : "1L", CostPrice = 100m, SellingPrice = 130m,
            Barcode = i % 3 == 0 ? $"89{sfx}{i:D5}" : null, StockQuantity = i % 2 == 0 ? 7m : null,
        }).ToList();

        await using var db = new BoutiqueDbContext(options, tenant);
        var preview = await new ImportPreview_Handler(db, tenant).Handle(new ImportPreview_Query { Rows = rows }, default);
        Assert.True(preview.IsSuccess, preview.Error);
        Assert.Equal(400, preview.Data!.ValidRows);

        var clock = Stopwatch.StartNew();
        var commit = await new ImportCommit_Handler(db, tenant, new Owner()).Handle(
            new ImportCommit_Command { PreviewBatchId = preview.Data.PreviewBatchId, BatchHash = preview.Data.BatchHash, Rows = rows }, default);
        clock.Stop();
        Assert.True(commit.IsSuccess, commit.Error);
        Assert.Equal(400, commit.Data!.ImportedRows);
        _out.WriteLine($"W6-C01: 400 rows (200 products, 200 with stock, 133 barcodes) imported in {clock.ElapsedMilliseconds} ms.");

        db.ChangeTracker.Clear();
        Assert.Equal(200, await db.Products.IgnoreQueryFilters().CountAsync(p => p.TenantId == tid && p.ProductCode.StartsWith("SYNC01-")));
        Assert.Equal(400, await db.ProductVariants.IgnoreQueryFilters().CountAsync(v => v.TenantId == tid && v.Sku.StartsWith("SYNC01-")));
        Assert.Equal(133, await db.ProductVariantBarcodes.IgnoreQueryFilters().CountAsync(b => b.TenantId == tid));
        Assert.Equal(200, await db.InventoryStocks.IgnoreQueryFilters().CountAsync(s => s.TenantId == tid));
        Assert.Equal(1400m, await db.InventoryStocks.IgnoreQueryFilters().Where(s => s.TenantId == tid).SumAsync(s => s.QuantityOnHand));
        Assert.Equal(200, await db.InventoryLedger.IgnoreQueryFilters().CountAsync(l => l.TenantId == tid && l.MovementType == MovementType.StockEntry));
        // Every stock row is placed at the main shop, and the places add up to the company total.
        var placed = await db.LocationStocks.IgnoreQueryFilters().Where(l => l.TenantId == tid).ToListAsync();
        Assert.Equal(1400m, placed.Sum(l => l.QuantityOnHand));
        Assert.All(placed, l => Assert.Equal(shopId, l.ShopId));
        // Two variants of one product point to the same product.
        var pair = await db.ProductVariants.IgnoreQueryFilters().Where(v => v.TenantId == tid && (v.Sku == $"SYNC01-{sfx}-0001" || v.Sku == $"SYNC01-{sfx}-0002"))
            .Select(v => v.ProductId).Distinct().CountAsync();
        Assert.Equal(1, pair);

        // The same rows again add nothing.
        var again = await new ImportPreview_Handler(db, tenant).Handle(new ImportPreview_Query { Rows = rows }, default);
        var replay = await new ImportCommit_Handler(db, tenant, new Owner()).Handle(
            new ImportCommit_Command { PreviewBatchId = again.Data!.PreviewBatchId, BatchHash = again.Data.BatchHash, Rows = rows }, default);
        Assert.True(replay.IsSuccess, replay.Error);
        Assert.Equal(0, replay.Data!.ImportedRows);
        Assert.Equal(400, replay.Data.AlreadyImportedRows);
        db.ChangeTracker.Clear();
        Assert.Equal(400, await db.ProductVariants.IgnoreQueryFilters().CountAsync(v => v.TenantId == tid && v.Sku.StartsWith("SYNC01-")));
        Assert.Equal(1400m, await db.InventoryStocks.IgnoreQueryFilters().Where(s => s.TenantId == tid).SumAsync(s => s.QuantityOnHand));
    }
}
