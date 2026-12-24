using BoutiquePOS.Application.Features.Inventory.StockEntry;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

// C4 final run (G-22, Part C Golden Day): Stock Entry feeds the moving weighted
// average. Golden Day: 10 @ 60 then 5 @ 66 -> average 62, value 930 for 15 units.
public class AddStockEntry_CostTests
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

    private class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; set; } = Guid.NewGuid();
        public Guid TenantId { get; set; }
        public string Email => "owner@test";
        public string Role => "BoutiqueOwner";
    }

    private class TestAuditLog : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private static BoutiqueDbContext NewDb(Guid tid)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(ConnectionString).Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tid });
    }

    private static async Task<Guid> SeedVariant(BoutiqueDbContext db, Guid tid)
    {
        var sfx = Guid.NewGuid().ToString("N")[..8];
        var cat = new Category { TenantId = tid, Name = "Cat-" + sfx, IsActive = true };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();
        var prod = new Product
        {
            TenantId = tid, Name = "Tee-" + sfx, ProductCode = "PC-" + sfx, CategoryId = cat.Id,
            GstRate = 18m, IsTaxInclusive = false, IsActive = true,
        };
        db.Products.Add(prod);
        await db.SaveChangesAsync();
        var variant = new ProductVariant
        {
            TenantId = tid, ProductId = prod.Id, Sku = "SKU-" + sfx, CostPrice = 60m, SellingPrice = 100m, IsActive = true,
        };
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();
        return variant.Id;
    }

    private static Task<BoutiquePOS.Application.Common.Result<AddStockEntry_Response>> Enter(
        BoutiqueDbContext db, Guid tid, Guid variantId, int qty, decimal cost, string? key = null, bool noKey = false)
        => new AddStockEntry_Handler(db, new TestTenantContext { TenantId = tid },
                new TestUserContext { TenantId = tid }, new TestAuditLog())
            .Handle(new AddStockEntry_Command
            {
                ProductVariantId = variantId, Quantity = qty, CostPrice = cost,
                EntryDate = DateOnly.FromDateTime(DateTime.UtcNow),
                OperationKey = noKey ? null : key ?? Guid.NewGuid().ToString(),
            }, CancellationToken.None);

    private static async Task<(decimal Qty, int Entries, int Ledger)> StockOf(Guid tid, Guid variantId)
    {
        await using var db = NewDb(tid);
        var qty = await db.InventoryStocks.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.TenantId == tid && s.ProductVariantId == variantId).Select(s => s.QuantityOnHand).SingleAsync();
        var entries = await db.StockEntries.IgnoreQueryFilters().AsNoTracking().CountAsync(e => e.TenantId == tid && e.ProductVariantId == variantId);
        var ledger = await db.InventoryLedger.IgnoreQueryFilters().AsNoTracking().CountAsync(l => l.TenantId == tid && l.ProductVariantId == variantId);
        return (qty, entries, ledger);
    }

    // W6-0a (GAP-W6-003, cross-track F-01 class): a stock entry needs a key; a retry with the key returns the first
    // entry and adds nothing; the same key with another request is refused; two sends of one key at once add once.
    [Fact]
    public async Task StockEntry_needs_a_key_and_a_retry_adds_the_stock_once()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var variantId = await SeedVariant(db, tid);

        var noKey = await Enter(db, tid, variantId, 5, 60m, noKey: true);
        Assert.False(noKey.IsSuccess);
        Assert.Equal(StockEntryErrors.Invalid, noKey.Code);

        var key = Guid.NewGuid().ToString();
        var first = await Enter(db, tid, variantId, 5, 60m, key);
        Assert.True(first.IsSuccess, first.Error);
        Assert.False(first.Data!.IsReplay);

        // Lost answer: the same request again with the same key (a new context, like a new HTTP request).
        using (var db2 = NewDb(tid))
        {
            var again = await Enter(db2, tid, variantId, 5, 60m, key);
            Assert.True(again.IsSuccess, again.Error);
            Assert.True(again.Data!.IsReplay);
            Assert.Equal(first.Data.StockEntryId, again.Data.StockEntryId);
        }
        using (var db3 = NewDb(tid))
        {
            var other = await Enter(db3, tid, variantId, 7, 60m, key);
            Assert.False(other.IsSuccess);
            Assert.Equal(StockEntryErrors.KeyConflict, other.Code);
        }
        Assert.Equal((5m, 1, 1), await StockOf(tid, variantId));
    }

    [Fact]
    public async Task StockEntry_sent_twice_at_once_with_one_key_adds_once_and_two_keys_add_both()
    {
        var tid = Guid.NewGuid();
        Guid variantId;
        using (var seed = NewDb(tid)) variantId = await SeedVariant(seed, tid);

        var key = Guid.NewGuid().ToString();
        async Task<BoutiquePOS.Application.Common.Result<AddStockEntry_Response>> Send(string k, int qty)
        {
            await using var db = NewDb(tid);
            return await Enter(db, tid, variantId, qty, 50m, k);
        }
        var same = await Task.WhenAll(Send(key, 4), Send(key, 4));
        Assert.All(same, r => Assert.True(r.IsSuccess, r.Error));
        Assert.Equal(same[0].Data!.StockEntryId, same[1].Data!.StockEntryId);
        Assert.Equal((4m, 1, 1), await StockOf(tid, variantId));

        // Two different entries at once: both count, no quantity lost (the stock row is locked).
        var both = await Task.WhenAll(Send(Guid.NewGuid().ToString(), 3), Send(Guid.NewGuid().ToString(), 6));
        Assert.All(both, r => Assert.True(r.IsSuccess, r.Error));
        Assert.Equal((13m, 3, 3), await StockOf(tid, variantId));
    }

    [Fact]
    public async Task StockEntry_SetsAndMovesWeightedAverage_GoldenDayFigures()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var variantId = await SeedVariant(db, tid);

        var first = await Enter(db, tid, variantId, 10, 60m);
        Assert.True(first.IsSuccess, first.Error);
        var stock = await db.InventoryStocks.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(s => s.TenantId == tid && s.ProductVariantId == variantId);
        Assert.Equal(10m, stock.QuantityOnHand);
        Assert.Equal(60m, stock.AverageCost);
        Assert.Equal(600m, stock.TotalCostValue);

        var second = await Enter(db, tid, variantId, 5, 66m);
        Assert.True(second.IsSuccess, second.Error);
        stock = await db.InventoryStocks.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(s => s.TenantId == tid && s.ProductVariantId == variantId);
        Assert.Equal(15m, stock.QuantityOnHand);
        Assert.Equal(62m, stock.AverageCost);
        Assert.Equal(930m, stock.TotalCostValue);

        var ledger = await db.InventoryLedger.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.TenantId == tid && l.ProductVariantId == variantId)
            .OrderBy(l => l.QuantityAfter).ToListAsync();
        Assert.Equal(2, ledger.Count);
        Assert.Equal(60m, ledger[0].UnitCost);
        Assert.Equal(600m, ledger[0].CostDelta);
        Assert.Equal(66m, ledger[1].UnitCost);
        Assert.Equal(330m, ledger[1].CostDelta);
    }

    [Fact]
    public async Task StockEntry_OnStockWithUnknownCost_KeepsCostUnknown()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var variantId = await SeedVariant(db, tid);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid, ProductVariantId = variantId, QuantityOnHand = 4m,
            AverageCost = null, TotalCostValue = null, LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var result = await Enter(db, tid, variantId, 6, 60m);
        Assert.True(result.IsSuccess, result.Error);

        var stock = await db.InventoryStocks.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(s => s.TenantId == tid && s.ProductVariantId == variantId);
        Assert.Equal(10m, stock.QuantityOnHand);
        Assert.Null(stock.AverageCost);
        var ledger = await db.InventoryLedger.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(l => l.TenantId == tid && l.ProductVariantId == variantId);
        Assert.Null(ledger.UnitCost);
        Assert.Null(ledger.CostDelta);
    }
}
