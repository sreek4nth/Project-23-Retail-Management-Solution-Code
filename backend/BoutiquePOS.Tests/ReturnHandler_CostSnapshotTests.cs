// C4 ADR 001 - ProcessReturn_Handler cost snapshot tests.
// Verifies: SaleReturnItem copies cost + tax snapshots from the ORIGINAL
// sale line (not from current stock), and returned stock merges into
// InventoryStock via weighted average at the original cost.

using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class ReturnHandler_CostSnapshotTests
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
        t.SetTenant(tid, "c4-return-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task<(Sale Sale, SaleItem SaleItem, ProductVariant Variant)>
        SeedSaleWithItem(BoutiqueDbContext db, Guid tid, string suffix,
                         decimal quantitySold,
                         decimal? saleItemUnitCostSnapshot)
    {
        var cat = new Category { TenantId = tid, Name = "C4RetCat-" + suffix };
        var prod = new Product
        {
            TenantId = tid,
            Name = "C4RetProd-" + suffix,
            ProductCode = "C4R-" + suffix,
            HsnCode = "6109",
            CategoryId = cat.Id,
            GstRate = 18m,
            IsTaxInclusive = false,
            IsActive = true,
        };
        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "C4RSKU-" + suffix,
            CostPrice = 0m,
            SellingPrice = 100m,
            IsActive = true,
        };
        var sale = new Sale
        {
            TenantId = tid,
            CashierUserId = Guid.NewGuid(),
            SubTotal = quantitySold * 100m,
            TaxableTotal = quantitySold * 100m,
            GstTotal = quantitySold * 18m,
            GrandTotal = quantitySold * 118m,
        };
        var saleItem = new SaleItem
        {
            TenantId = tid,
            SaleId = sale.Id,
            ProductVariantId = variant.Id,
            Quantity = quantitySold,
            UnitPrice = 100m,
            GstRate = 18m,
            TaxInclusiveSnapshot = false,
            TaxableAmount = quantitySold * 100m,
            GstAmount = quantitySold * 18m,
            LineTotal = quantitySold * 118m,
            ProductNameSnapshot = "C4RetProd-" + suffix,
            ProductCodeSnapshot = "C4R-" + suffix,
            SkuSnapshot = "C4RSKU-" + suffix,
            HsnCodeSnapshot = "6109",
            UnitCostSnapshot = saleItemUnitCostSnapshot,
        };
        sale.Items.Add(saleItem);
        db.Categories.Add(cat);
        db.Products.Add(prod);
        db.ProductVariants.Add(variant);
        db.Sales.Add(sale);
        await db.SaveChangesAsync();
        return (sale, saleItem, variant);
    }

    [PostgreSqlC1Fact]
    public async Task Return_CapturesSnapshotsFromOriginalSaleLine()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        // Original sale: 5 units @ 100 (taxable) + 18% GST, at cost 60.00
        var (sale, saleItem, variant) = await SeedSaleWithItem(
            db, tid, suffix, quantitySold: 5m, saleItemUnitCostSnapshot: 60m);

        // Existing stock row: 10 units @ avg 62.00 (post-sale state)
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid,
            ProductVariantId = variant.Id,
            QuantityOnHand = 10m,
            AverageCost = 62m,
            TotalCostValue = 620m,
            LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var handler = new ProcessReturn_Handler(db, NewTenant(tid, suffix), new TestUserContext());

        // Return 1 of 5 units
        var cmd = new ProcessReturn_Command
        {
            OriginalSaleId = sale.Id,
            ReturnReason = "Customer changed mind",
            Items = new List<ReturnItemInput>
            {
                new() { SaleItemId = saleItem.Id, ReturnQuantity = 1m }
            }
        };

        var result = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        db.ChangeTracker.Clear();

        // Snapshot copies from OriginalSaleItem
        var returnItem = await db.SaleReturnItems
            .IgnoreQueryFilters()
            .SingleAsync(ri => ri.OriginalSaleItemId == saleItem.Id);
        Assert.Equal(60m, returnItem.UnitCostSnapshot);
        Assert.Equal(18m, returnItem.GstRateSnapshot);
        Assert.Equal(18m, returnItem.GstAmountSnapshot);   // 18 * (1/5) = 3.6? wait -
                                                          // original GstAmount = 5*18 = 90; 90*(1/5)=18
        Assert.Equal(100m, returnItem.TaxableAmountSnapshot); // 500 * (1/5) = 100
        Assert.False(returnItem.TaxInclusiveSnapshot);

        // Weighted-average merge: (10*62 + 1*60)/11 = (620+60)/11 = 680/11 = 61.818... rounded to 4dp = 61.8182
        var stock = await db.InventoryStocks
            .IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(11m, stock.QuantityOnHand);
        Assert.NotNull(stock.AverageCost);
        Assert.Equal(61.8182m, decimal.Round(stock.AverageCost!.Value, 4));
        Assert.Equal(680m, stock.TotalCostValue);

        // Ledger cost fields
        var ledger = await db.InventoryLedger
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id && l.MovementType == MovementType.SaleReturn);
        Assert.Equal(60m, ledger.UnitCost);
        Assert.Equal(60m, ledger.CostDelta);   // 1 × 60

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Return_HandlesUnknownCostSnapshot()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        // Original sale with unknown cost (pre-C4)
        var (sale, saleItem, variant) = await SeedSaleWithItem(
            db, tid, suffix, quantitySold: 5m, saleItemUnitCostSnapshot: null);

        // Existing stock row with known average (from post-C4 receipts)
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid,
            ProductVariantId = variant.Id,
            QuantityOnHand = 10m,
            AverageCost = 62m,
            TotalCostValue = 620m,
            LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var handler = new ProcessReturn_Handler(db, NewTenant(tid, suffix), new TestUserContext());

        var cmd = new ProcessReturn_Command
        {
            OriginalSaleId = sale.Id,
            ReturnReason = "Wrong size",
            Items = new List<ReturnItemInput>
            {
                new() { SaleItemId = saleItem.Id, ReturnQuantity = 1m }
            }
        };

        var result = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        db.ChangeTracker.Clear();

        // Snapshot is NULL (honest unknown cost)
        var returnItem = await db.SaleReturnItems
            .IgnoreQueryFilters()
            .SingleAsync(ri => ri.OriginalSaleItemId == saleItem.Id);
        Assert.Null(returnItem.UnitCostSnapshot);
        Assert.Equal(18m, returnItem.GstRateSnapshot);
        Assert.NotNull(returnItem.GstAmountSnapshot);   // tax still snapshotted
        Assert.NotNull(returnItem.TaxableAmountSnapshot);

        // Stock quantity +1, AverageCost unchanged (60.00 didn't propagate)
        var stock = await db.InventoryStocks
            .IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(11m, stock.QuantityOnHand);
        Assert.Equal(62m, stock.AverageCost);
        Assert.Equal(682m, stock.TotalCostValue);   // 62 * 11 = 682 (average extended, no merge)

        // Ledger cost fields NULL
        var ledger = await db.InventoryLedger
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id && l.MovementType == MovementType.SaleReturn);
        Assert.Null(ledger.UnitCost);
        Assert.Null(ledger.CostDelta);

        await tx.RollbackAsync();
    }
}
