// C3 Item 1: Complete Sale tend,er mapping  ? persistence, invoice, stock.
// Verifies cashReceived/cashApplied/changeGiven/operator flow from command to DB.

using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class CompleteSaleTenderMappingTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "Cashier";
    }

    private sealed class TestInvoiceGen : IInvoiceNumberGenerator
    {
        private int _n;
        public Task<string> GenerateNextInvoiceNumberAsync(CancellationToken ct = default)
            => Task.FromResult("INV-" + (++_n).ToString("D6"));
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
        t.SetTenant(tid, "c3-tender-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task<Guid> SeedVariantWithStock(
        BoutiqueDbContext db, Guid tid, decimal sellingPrice, decimal stock)
    {
        var cat = new Category { TenantId = tid, Name = "Cat-" + Guid.NewGuid().ToString("N")[..6], IsActive = true };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var prod = new Product
        {
            TenantId = tid,
            Name = "Widget",
            ProductCode = "PC-" + Guid.NewGuid().ToString("N")[..6],
            CategoryId = cat.Id,
            GstRate = 0m,
            IsTaxInclusive = false,
            IsActive = true
        };
        db.Products.Add(prod);
        await db.SaveChangesAsync();

        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            CostPrice = sellingPrice / 2,
            SellingPrice = sellingPrice,
            IsActive = true
        };
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();

        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid,
            ProductVariantId = variant.Id,
            QuantityOnHand = stock,
            LastUpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        return variant.Id;
    }

    private static CompleteSale_Handler MakeHandler(BoutiqueDbContext db, Guid tid)
    {
        var tenant = (ITenantContext)NewTenant(tid, "x");
        var user = new TestUserContext();
        TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId).GetAwaiter().GetResult(); // C4 P0-6
        return new CompleteSale_Handler(
            db,
            tenant,
            user,
            new TestInvoiceGen(),
            new AuditLogService(db, tenant, user, new Microsoft.AspNetCore.Http.HttpContextAccessor()),
            new StoreCreditService(db));
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_CashWithReceivedAndChange_PersistsTenderFields()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var handler = MakeHandler(db, tid);
        var cmd = new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1 } },
            Payments = new List<CompleteSalePaymentInput>
            {
                new()
                {
                    PaymentMode = PaymentMode.Cash,
                    Amount = 100m,
                    CashReceived = 150m,
                    CashApplied = 100m,
                    ChangeGiven = 50m,
                }
            },
            AcknowledgedGrandTotal = 100m,
        };
        var r = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(r.IsSuccess, r.Error);
        var split = await db.PaymentSplits.FirstAsync(x => x.Payment.SaleId == r.Data!.SaleId);
        Assert.Equal(150m, split.CashReceived);
        Assert.Equal(100m, split.CashApplied);
        Assert.Equal(50m, split.ChangeGiven);
        Assert.True(split.IsManual);
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_UpiWithReferenceAndOperator_PersistsTenderFields()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var handler = MakeHandler(db, tid);
        var cmd = new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1 } },
            Payments = new List<CompleteSalePaymentInput>
            {
                new()
                {
                    PaymentMode = PaymentMode.UPI,
                    Amount = 100m,
                    ReferenceNumber = "UPI-REF-XYZ",
                    Operator = "cashier1",
                }
            },
            AcknowledgedGrandTotal = 100m,
        };
        var r = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(r.IsSuccess, r.Error);
        var split = await db.PaymentSplits.FirstAsync(x => x.Payment.SaleId == r.Data!.SaleId);
        Assert.Equal("UPI-REF-XYZ", split.ReferenceNumber);
        Assert.Equal("cashier1", split.Operator);
        Assert.True(split.IsManual);
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_CardWithReferenceAndOperator_PersistsTenderFields()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var handler = MakeHandler(db, tid);
        var cmd = new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1 } },
            Payments = new List<CompleteSalePaymentInput>
            {
                new()
                {
                    PaymentMode = PaymentMode.Card,
                    Amount = 100m,
                    ReferenceNumber = "CARD-AUTH-123",
                    Operator = "cashier2",
                }
            },
            AcknowledgedGrandTotal = 100m,
        };
        var r = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(r.IsSuccess, r.Error);
        var split = await db.PaymentSplits.FirstAsync(x => x.Payment.SaleId == r.Data!.SaleId);
        Assert.Equal("CARD-AUTH-123", split.ReferenceNumber);
        Assert.Equal("cashier2", split.Operator);
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_SplitCashAndUpi_ReconcilesAndPersistsBothSplits()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariantWithStock(db, tid, 200.70m, 5m);
        var handler = MakeHandler(db, tid);
        var cmd = new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1 } },
            Payments = new List<CompleteSalePaymentInput>
            {
                new()
                {
                    PaymentMode = PaymentMode.Cash,
                    Amount = 100m,
                    CashReceived = 100m,
                    CashApplied = 100m,
                    ChangeGiven = 0m,
                },
                new()
                {
                    PaymentMode = PaymentMode.UPI,
                    Amount = 100.70m,
                    ReferenceNumber = "UPI-SPLIT-1",
                    Operator = "cashier3",
                },
            },
            AcknowledgedGrandTotal = 200.70m,
        };
        var r = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(r.IsSuccess, r.Error);
        var splits = await db.PaymentSplits.Where(x => x.Payment.SaleId == r.Data!.SaleId).OrderBy(x => x.Amount).ToListAsync();
        Assert.Equal(2, splits.Count);
        Assert.Equal(100m, splits[0].CashReceived);
        Assert.Equal(100.70m, splits[1].Amount);
        Assert.Equal("UPI-SPLIT-1", splits[1].ReferenceNumber);
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_PersistsInvoiceAndSaleTotals_StockUnchanged()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariantWithStock(db, tid, 100m, 10m);
        var handler = MakeHandler(db, tid);
        var cmd = new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 2 } },
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 200m, CashReceived = 200m, CashApplied = 200m, ChangeGiven = 0m }
            },
            AcknowledgedGrandTotal = 200m,
        };
        var r = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(r.IsSuccess, r.Error);
        var sale = await db.Sales.FirstAsync(x => x.Id == r.Data!.SaleId);
        Assert.Equal(200m, sale.GrandTotal);
        var inv = await db.Invoices.FirstAsync(x => x.SaleId == sale.Id);
        Assert.Equal(r.Data!.InvoiceNumber, inv.InvoiceNumber);
        // Stock IS decremented atomically in CompleteSale_Handler (line 439:
        // SET QuantityOnHand = QuantityOnHand - qty, guarded by >= qty).
        // The update runs as raw SQL, so use AsNoTracking to read the DB value
        // (the change tracker would otherwise return the pre-update seeded instance).
        var stockAfter = await db.InventoryStocks
            .AsNoTracking()
            .FirstAsync(x => x.ProductVariantId == variantId);
        Assert.Equal(8m, stockAfter.QuantityOnHand);

        // Movement recorded for this sale.
        var movement = await db.SalesInventoryMovements
            .AsNoTracking()
            .FirstAsync(m => m.SaleId == r.Data!.SaleId && m.ProductVariantId == variantId);
        Assert.Equal(2m, movement.QuantityDeducted);
        await tx.RollbackAsync();
    }
}
