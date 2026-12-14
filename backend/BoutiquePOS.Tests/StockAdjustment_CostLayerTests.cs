// C4 ADR 001 - AdjustStock_Handler cost integration tests.
// Verifies: positive adjustments create cost layer + weighted-average merge;
// negative adjustments consume cost without touching layers.

using BoutiquePOS.Application.Features.Inventory.StockAdjustment;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class StockAdjustment_CostLayerTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private static (string Cs, string Suffix) GetConfig()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        var b = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(
            string.Equals("boutiquepos_c1", b.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return (cs!, Guid.NewGuid().ToString("N")[..8]);
    }

    private static TenantContext NewTenant(Guid tid, string suffix)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "c4-adjust-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task<(ProductVariant Variant, InventoryStock Stock)> SeedVariantWithStock(
        BoutiqueDbContext db, Guid tid, string suffix,
        decimal quantityOnHand, decimal? averageCost,
        decimal variantCostPrice = 0m)
    {
        var cat = new Category { TenantId = tid, Name = "C4AdjCat-" + suffix };
        var prod = new Product
        {
            TenantId = tid,
            Name = "C4AdjProd-" + suffix,
            ProductCode = "C4A-" + suffix,
            HsnCode = "6109",
            CategoryId = cat.Id,
            GstRate = 0m,
            IsTaxInclusive = false,
            IsActive = true,
        };
        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "C4ASKU-" + suffix,
            CostPrice = variantCostPrice,
            SellingPrice = 100m,
            IsActive = true,
        };
        var stock = new InventoryStock
        {
            TenantId = tid,
            ProductVariantId = variant.Id,
            QuantityOnHand = quantityOnHand,
            AverageCost = averageCost,
            TotalCostValue = averageCost.HasValue ? quantityOnHand * averageCost.Value : null,
            LastUpdatedAt = DateTime.UtcNow,
        };
        db.Categories.Add(cat);
        db.Products.Add(prod);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(stock);
        await db.SaveChangesAsync();
        return (variant, stock);
    }

    [PostgreSqlC1Fact]
    public async Task PositiveAdjustment_FoundStock_CreatesCostLayerAndUpdatesAverage()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (variant, _) = await SeedVariantWithStock(db, tid, suffix,
            quantityOnHand: 10m, averageCost: 60m);

        var handler = new AdjustStock_Handler(db, NewTenant(tid, suffix), new TestUserContext());

        var cmd = new AdjustStock_Command
        {
            ProductVariantId = variant.Id,
            AdjustmentType = AdjustmentType.FoundStock,
            QuantityChange = 5,
            UnitCost = 66m,
            Reason = "Found in warehouse - unaccounted stock"
        };

        var result = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        db.ChangeTracker.Clear();

        // Cost layer created
        var layer = await db.StockCostLayers
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id);
        Assert.Equal(66m, layer.UnitCost);
        Assert.Equal(5m, layer.RemainingQuantity);
        Assert.False(layer.IsEstimated);
        Assert.Equal(CostLayerReferenceType.Adjustment, layer.ReferenceType);

        // Weighted-average merge: (10*60 + 5*66)/15 = 930/15 = 62.00
        var stock = await db.InventoryStocks
            .IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(15m, stock.QuantityOnHand);
        Assert.Equal(62m, stock.AverageCost);
        Assert.Equal(930m, stock.TotalCostValue);

        // Ledger records cost
        var ledger = await db.InventoryLedger
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id && l.MovementType == MovementType.Adjustment);
        Assert.Equal(66m, ledger.UnitCost);
        Assert.Equal(330m, ledger.CostDelta);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task NegativeAdjustment_Damage_ConsumesCostWithoutLayer()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (variant, _) = await SeedVariantWithStock(db, tid, suffix,
            quantityOnHand: 10m, averageCost: 60m);

        var handler = new AdjustStock_Handler(db, NewTenant(tid, suffix), new TestUserContext());

        var cmd = new AdjustStock_Command
        {
            ProductVariantId = variant.Id,
            AdjustmentType = AdjustmentType.Damage,
            QuantityChange = -3,
            Reason = "Water damage in storage"
        };

        var result = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        db.ChangeTracker.Clear();

        // No cost layer for outward movement
        var layerCount = await db.StockCostLayers
            .IgnoreQueryFilters()
            .CountAsync(l => l.ProductVariantId == variant.Id);
        Assert.Equal(0, layerCount);

        // Stock decremented, average unchanged
        var stock = await db.InventoryStocks
            .IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(7m, stock.QuantityOnHand);
        Assert.Equal(60m, stock.AverageCost);
        Assert.Equal(420m, stock.TotalCostValue);

        // Ledger records the cost basis of the damage
        var ledger = await db.InventoryLedger
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id && l.MovementType == MovementType.Adjustment);
        Assert.Equal(60m, ledger.UnitCost);
        Assert.Equal(-180m, ledger.CostDelta);

        await tx.RollbackAsync();
    }
}
