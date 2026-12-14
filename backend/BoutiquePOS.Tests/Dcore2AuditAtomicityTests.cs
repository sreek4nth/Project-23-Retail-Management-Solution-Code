using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

/// <summary>
/// D-CORE-2 (Option A) verification: the audit row for a sale must be
/// committed in the SAME transaction as the sale, invoice, payment and
/// stock rows. If posting fails, no audit row is left behind.
/// </summary>
public class Dcore2AuditAtomicityTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private sealed record Seeded(
        Guid TenantId, Guid VariantId, Guid CustomerId);

    private static async Task<Seeded> SeedAsync(
        BoutiqueDbContext db, TenantContext tenant, string suffix, int stockQty)
    {
        var tenantId = tenant.TenantId;
        var category = new Category { TenantId = tenantId, Name = "D2-Cat-" + suffix };
        var product = new Product
        {
            TenantId = tenantId,
            Name = "D2 Product " + suffix,
            ProductCode = "D2-PC-" + suffix,
            HsnCode = "6109",
            CategoryId = category.Id,
            GstRate = 5m,
            IsActive = true
        };
        var variant = new ProductVariant
        {
            TenantId = tenantId,
            ProductId = product.Id,
            Sku = "D2-SKU-" + suffix,
            Size = "M",
            Color = "Red",
            SellingPrice = 500m,
            IsActive = true
        };
        var stock = new InventoryStock
        {
            TenantId = tenantId,
            ProductVariantId = variant.Id,
            QuantityOnHand = stockQty,
            LastUpdatedAt = DateTime.UtcNow
        };
        var customer = new Customer
        {
            TenantId = tenantId,
            Name = "D2 Customer " + suffix,
            MobileNumber = "9876500000",
            Address = "1 Atomic Lane"
        };

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(stock);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        return new Seeded(tenantId, variant.Id, customer.Id);
    }

    [PostgreSqlC1Fact]
    public async Task Successful_Sale_Writes_Audit_Row_Inside_Transaction()
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(connectionString));

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        Assert.True(
            string.Equals("boutiquepos_c1", builder.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use the boutiquepos_c1 database.");

        var tenantId = Guid.NewGuid();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "d2-ok-" + suffix);

        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new BoutiqueDbContext(options, tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();

        var seeded = await SeedAsync(db, tenant, suffix, stockQty: 10);

        var userContext = new TestUserContext();
        var invoiceGenerator = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
        var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGenerator, auditLog , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6

        var command = new CompleteSale_Command
        {
            CustomerId = seeded.CustomerId,
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = seeded.VariantId, Quantity = 2 }
            },
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 1050m, CashReceived = 1050m }
            }
        };

        var result = await handler.Handle(command, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        var saleId = result.Data!.SaleId;

        // Audit row MUST exist and reference this sale
        var auditRow = await db.AuditLogs
            .FirstOrDefaultAsync(a => a.EntityId == saleId
                                   && a.EntityType == "Sale"
                                   && a.Action == AuditAction.InvoiceGenerated);

        Assert.NotNull(auditRow);
        Assert.Equal(tenantId, auditRow.TenantId);
        Assert.Equal(userContext.UserId, auditRow.UserId);

        // Rollback ? nothing persists
    }

    [PostgreSqlC1Fact]
    public async Task Failed_Sale_With_Insufficient_Stock_Leaves_No_Audit_Row()
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(connectionString));

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        Assert.True(
            string.Equals("boutiquepos_c1", builder.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use the boutiquepos_c1 database.");

        var tenantId = Guid.NewGuid();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "d2-fail-" + suffix);

        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new BoutiqueDbContext(options, tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();

        // Seed with only 1 unit in stock
        var seeded = await SeedAsync(db, tenant, suffix, stockQty: 1);

        var userContext = new TestUserContext();
        var invoiceGenerator = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
        var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGenerator, auditLog , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6

        // Request 5 units ? will fail at the atomic UPDATE
        var command = new CompleteSale_Command
        {
            CustomerId = seeded.CustomerId,
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = seeded.VariantId, Quantity = 5 }
            },
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 2500m, CashReceived = 2500m }
            }
        };

        var result = await handler.Handle(command, CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Contains("Insufficient stock", result.Error);

        // No audit row for this tenant should exist for a Sale action
        var auditRowCount = await db.AuditLogs
            .CountAsync(a => a.TenantId == tenantId
                          && a.Action == AuditAction.InvoiceGenerated
                          && a.EntityType == "Sale");

        Assert.Equal(0, auditRowCount);

        // No sale should exist either
        var saleCount = await db.Sales.CountAsync(s => s.TenantId == tenantId);
        Assert.Equal(0, saleCount);

        // Rollback ? nothing persists
    }
}
