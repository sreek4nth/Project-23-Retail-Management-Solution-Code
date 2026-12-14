// C4 ADR 001 - CompleteSale_Handler cost capture tests.
// Verifies: SaleItem.UnitCostSnapshot captured from current AverageCost,
// InventoryLedger records UnitCost/CostDelta, TotalCostValue recalculated
// on sale, and NULL-cost variants produce NULL snapshots (not zero).

using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Services;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class CompleteSale_CostLayerTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private sealed class NoopAuditLog : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
                             Guid? entityId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public void LogInTransaction(AuditAction action, string entityType,
                                     string description, Guid? entityId = null) { }
    }

    private sealed class FakeInvoiceNumberGenerator : IInvoiceNumberGenerator
    {
        private int _counter;
        public Task<string> GenerateNextInvoiceNumberAsync(CancellationToken cancellationToken = default)
            => Task.FromResult($"TEST-INV-{Interlocked.Increment(ref _counter):D4}");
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
        t.SetTenant(tid, "c4-sale-cost-" + suffix);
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
        decimal quantityOnHand, decimal? averageCost)
    {
        var cat = new Category { TenantId = tid, Name = "C4SaleCat-" + suffix };
        var prod = new Product
        {
            TenantId = tid,
            Name = "C4SaleProd-" + suffix,
            ProductCode = "C4S-" + suffix,
            HsnCode = "6109",
            CategoryId = cat.Id,
            GstRate = 0m,             // zero GST for deterministic totals
            IsTaxInclusive = false,
            IsActive = true,
        };
        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "C4SSKU-" + suffix,
            CostPrice = 0m,
            SellingPrice = 100m,      // 3 units = 300.00 sale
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

    private static CompleteSale_Command BuildCommand(Guid variantId, decimal quantity, decimal paymentAmount, string opKey)
    {
        return new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = variantId, Quantity = quantity }
            },
            Payments = new List<CompleteSalePaymentInput>
            {
                new()
                {
                    PaymentMode = PaymentMode.Cash,
                    Amount = paymentAmount,
                    CashReceived = paymentAmount,
                    CashApplied = paymentAmount,
                    ChangeGiven = 0m,
                }
            },
            OperationKey = opKey,
            AcknowledgedGrandTotal = paymentAmount,
        };
    }

    [PostgreSqlC1Fact]
    public async Task Sale_CapturesUnitCostSnapshot_WhenStockHasPositiveAverage()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (variant, _) = await SeedVariantWithStock(db, tid, suffix,
            quantityOnHand: 10m, averageCost: 60m);

        var cashier = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, cashier.UserId); // C4 P0-6
        var handler = new CompleteSale_Handler(
            db,
            NewTenant(tid, suffix),
            cashier,
            new FakeInvoiceNumberGenerator(),
            new NoopAuditLog() , new StoreCreditService(db));

        var opKey = "test-" + suffix;
        var cmd = BuildCommand(variant.Id, quantity: 3m, paymentAmount: 300m, opKey);

        var result = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        db.ChangeTracker.Clear();

        // SaleItem should have captured the cost basis
        var saleItem = await db.SaleItems
            .IgnoreQueryFilters()
            .SingleAsync(si => si.ProductVariantId == variant.Id);
        Assert.Equal(60m, saleItem.UnitCostSnapshot);

        // Ledger should record cost with negative delta for the sale
        var ledger = await db.InventoryLedger
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id && l.MovementType == MovementType.Sale);
        Assert.Equal(60m, ledger.UnitCost);
        Assert.Equal(-180m, ledger.CostDelta);   // 3 units ? 60.00, negative

        // Stock should be decremented with recalculated TotalCostValue
        var stock = await db.InventoryStocks
            .IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(7m, stock.QuantityOnHand);
        Assert.Equal(60m, stock.AverageCost);       // unchanged on outward movement
        Assert.Equal(420m, stock.TotalCostValue);   // 7 ? 60

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Sale_SetsNullUnitCostSnapshot_WhenStockAverageIsUnknown()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (variant, _) = await SeedVariantWithStock(db, tid, suffix,
            quantityOnHand: 10m, averageCost: null);

        var cashier = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, cashier.UserId); // C4 P0-6
        var handler = new CompleteSale_Handler(
            db,
            NewTenant(tid, suffix),
            cashier,
            new FakeInvoiceNumberGenerator(),
            new NoopAuditLog() , new StoreCreditService(db));

        var opKey = "test-" + suffix;
        var cmd = BuildCommand(variant.Id, quantity: 3m, paymentAmount: 300m, opKey);

        var result = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        db.ChangeTracker.Clear();

        // SaleItem snapshot should be NULL (unknown cost, do not invent)
        var saleItem = await db.SaleItems
            .IgnoreQueryFilters()
            .SingleAsync(si => si.ProductVariantId == variant.Id);
        Assert.Null(saleItem.UnitCostSnapshot);

        // Ledger should record NULL cost fields
        var ledger = await db.InventoryLedger
            .IgnoreQueryFilters()
            .SingleAsync(l => l.ProductVariantId == variant.Id && l.MovementType == MovementType.Sale);
        Assert.Null(ledger.UnitCost);
        Assert.Null(ledger.CostDelta);

        // Stock decremented; TotalCostValue recalculated as COALESCE(NULL,0) * 7 = 0
        var stock = await db.InventoryStocks
            .IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == variant.Id);
        Assert.Equal(7m, stock.QuantityOnHand);
        Assert.Null(stock.AverageCost);
        Assert.Equal(0m, stock.TotalCostValue);   // COALESCE(NULL,0) * 7 = 0

        await tx.RollbackAsync();
    }
}
