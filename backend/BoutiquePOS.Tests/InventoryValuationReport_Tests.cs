using BoutiquePOS.Application.Features.Reports.InventoryValuation;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class InventoryValuationReport_Tests
{
    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
        ?? throw new InvalidOperationException("Set ConnectionStrings__DefaultConnection to the boutiquepos_c1 test database.");

    private class TestTenantContext : ITenantContext
    {
        public Guid TenantId { get; set; }
        public string TenantSlug => "test";
        public bool IsResolved => true;
    }

    private static BoutiqueDbContext NewDb(Guid tid)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(ConnectionString).Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tid });
    }

    private static async Task SeedStock(BoutiqueDbContext db, Guid tid,
        decimal qty, decimal? avg, decimal? value,
        decimal damagedQty = 0m, decimal? damagedValue = null)
    {
        var cat = new Category { TenantId = tid, Name = "Cat-" + Guid.NewGuid().ToString("N")[..6], IsActive = true };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();
        var prod = new Product
        {
            TenantId = tid, Name = "Widget", ProductCode = "PC-" + Guid.NewGuid().ToString("N")[..6],
            CategoryId = cat.Id, GstRate = 0m, IsTaxInclusive = false, IsActive = true,
        };
        db.Products.Add(prod);
        await db.SaveChangesAsync();
        var variant = new ProductVariant
        {
            TenantId = tid, ProductId = prod.Id, Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            CostPrice = 60m, SellingPrice = 100m, IsActive = true,
        };
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = qty,
            AverageCost = avg, TotalCostValue = value,
            DamagedQuantity = damagedQty, DamagedCostValue = damagedValue,
            LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static Task<BoutiquePOS.Application.Common.Result<InventoryValuationReportResponse>> Run(
        BoutiqueDbContext db, Guid tid)
        => new GetInventoryValuationReport_Handler(db, new TestTenantContext { TenantId = tid })
            .Handle(new GetInventoryValuationReport_Query(), CancellationToken.None);

    [Fact]
    public async Task GoldenDay_ThirteenUnits_ValueEightHundredSix()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        await SeedStock(db, tid, 13m, 62m, 806m);

        var r = await Run(db, tid);

        var row = Assert.Single(r.Data!.Rows);
        Assert.Equal(13m, row.SellableQuantity);
        Assert.Equal(62m, row.AverageCost);
        Assert.Equal(806m, r.Data.TotalSellableValue);
        Assert.Equal(0, r.Data.UnknownCostRowCount);
    }

    [Fact]
    public async Task DamagedStock_IsSeparate_FromSellableValue()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        await SeedStock(db, tid, 12m, 62m, 744m, damagedQty: 1m, damagedValue: 62m);

        var r = await Run(db, tid);

        Assert.Equal(744m, r.Data!.TotalSellableValue);
        Assert.Equal(62m, r.Data.TotalDamagedValue);
    }

    [Fact]
    public async Task UnknownCost_IsFlagged_AndNotTreatedAsZero()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        await SeedStock(db, tid, 5m, null, null);

        var r = await Run(db, tid);

        var row = Assert.Single(r.Data!.Rows);
        Assert.False(row.CostKnown);
        Assert.Null(row.SellableValue);
        Assert.Equal(1, r.Data.UnknownCostRowCount);
        Assert.Equal(0m, r.Data.TotalSellableValue);
    }

    // C4 final run (B.12): a stock row with no average cost but a stored 0 value
    // (what sale posting writes: COALESCE(AverageCost,0) x qty) is unknown, not ₹0.
    [Fact]
    public async Task NoAverageCost_StoredZeroValue_IsStillUnknown()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        await SeedStock(db, tid, 3m, null, 0m);

        var r = await Run(db, tid);

        var row = Assert.Single(r.Data!.Rows);
        Assert.False(row.CostKnown);
        Assert.Null(row.SellableValue);
        Assert.Equal(1, r.Data.UnknownCostRowCount);
        Assert.Equal(0m, r.Data.TotalSellableValue);
    }
}
