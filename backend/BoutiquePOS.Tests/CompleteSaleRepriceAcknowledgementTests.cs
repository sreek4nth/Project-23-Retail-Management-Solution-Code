using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Xunit;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;

namespace BoutiquePOS.Tests;

/// <summary>
/// C3: pre-posting guard -- the client must acknowledge the total it showed the
/// cashier, or the server rejects the sale if the computed total differs.
/// </summary>
public class CompleteSaleRepriceAcknowledgementTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private static (string CS, string Suffix) GetConfig()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        var b = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(string.Equals("boutiquepos_c1", b.Database, StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        return (cs!, Guid.NewGuid().ToString("N")[..8]);
    }

    private static TenantContext NewTenant(Guid tid, string suffix)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "c3-reprice-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task<(Guid V1, Guid V2)> SeedCatalogAndStock(
        BoutiqueDbContext db, Guid tid, string suffix)
    {
        var cat = new Category { TenantId = tid, Name = "Cat-" + suffix };
        db.Categories.Add(cat);

        var p1 = new Product
        {
            TenantId = tid, Name = "P1-" + suffix, ProductCode = "PC1-" + suffix,
            CategoryId = cat.Id, GstRate = 5m, IsTaxInclusive = false, IsActive = true
        };
        var p2 = new Product
        {
            TenantId = tid, Name = "P2-" + suffix, ProductCode = "PC2-" + suffix,
            CategoryId = cat.Id, GstRate = 18m, IsTaxInclusive = false, IsActive = true
        };
        db.Products.Add(p1);
        db.Products.Add(p2);

        var v1 = new ProductVariant
        {
            TenantId = tid, ProductId = p1.Id, Sku = "S1-" + suffix,
            SellingPrice = 100.00m, IsActive = true
        };
        var v2 = new ProductVariant
        {
            TenantId = tid, ProductId = p2.Id, Sku = "S2-" + suffix,
            SellingPrice = 100.00m, IsActive = true
        };
        db.ProductVariants.Add(v1);
        db.ProductVariants.Add(v2);
        await db.SaveChangesAsync();

        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = v1.Id, QuantityOnHand = 10 });
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = v2.Id, QuantityOnHand = 10 });
        await db.SaveChangesAsync();

        return (v1.Id, v2.Id);
    }

    private static CompleteSale_Command MakeCommand(Guid v1, Guid v2, decimal? acknowledged)
    {
        return new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = v1, Quantity = 1m },
                new() { ProductVariantId = v2, Quantity = 1m },
            },
            InvoiceDiscountType = DiscountType.Fixed,
            InvoiceDiscountValue = 20.00m,
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 200.70m, CashReceived = 200.70m }
            },
            OperationKey = "c3-reprice-" + Guid.NewGuid().ToString("N")[..16],
            AcknowledgedGrandTotal = acknowledged
        };
    }

    private static CompleteSale_Handler MakeHandler(
        BoutiqueDbContext db, TenantContext tenant, TestUserContext user)
    {
        var invoiceGenerator = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, user, new HttpContextAccessor());
        TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId).GetAwaiter().GetResult(); // C4 P0-6
        return new CompleteSale_Handler(db, tenant, user, invoiceGenerator, auditLog, new StoreCreditService(db));
    }

    [PostgreSqlC1Fact]
    public async Task AcknowledgedTotal_Mismatch_RejectsWithRepriceCode_AndWritesNoSale()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (v1, v2) = await SeedCatalogAndStock(db, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var handler = MakeHandler(db, tenant, user);

        var command = MakeCommand(v1, v2, acknowledged: 100.00m);
        var result = await handler.Handle(command, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("reprice_acknowledgement_required", result.Code);

        var saleCount = await db.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == tid);
        Assert.Equal(0, saleCount);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task AcknowledgedTotal_Match_PostsSale_WithExactTotals()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (v1, v2) = await SeedCatalogAndStock(db, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var handler = MakeHandler(db, tenant, user);

        var command = MakeCommand(v1, v2, acknowledged: 200.70m);
        var result = await handler.Handle(command, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(200.70m, result.Data!.GrandTotal);

        var sale = await db.Sales.IgnoreQueryFilters().SingleAsync(s => s.TenantId == tid);
        Assert.Equal(200.70m, sale.GrandTotal);
        Assert.Equal(180.00m, sale.TaxableTotal);
        Assert.Equal(20.70m, sale.GstTotal);

        var invoiceCount = await db.Invoices.IgnoreQueryFilters().CountAsync(i => i.TenantId == tid);
        Assert.Equal(1, invoiceCount);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task AcknowledgedTotal_Null_PostsSale_BackwardCompatible()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (v1, v2) = await SeedCatalogAndStock(db, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var handler = MakeHandler(db, tenant, user);

        var command = MakeCommand(v1, v2, acknowledged: null);
        var result = await handler.Handle(command, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(200.70m, result.Data!.GrandTotal);

        await tx.RollbackAsync();
    }
}
