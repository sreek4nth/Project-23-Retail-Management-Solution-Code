using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class Dcore2ConcurrencyTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    [PostgreSqlC1Fact]
    public async Task Concurrent_CompleteSale_With_Same_Key_Posts_Once_And_Verifies_All_Effects()
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(connectionString));

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        Assert.True(string.Equals("boutiquepos_c1", builder.Database, StringComparison.OrdinalIgnoreCase));

        var tenantId = Guid.NewGuid();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "c1-concurrency-" + suffix);

        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        var variantId = Guid.NewGuid();
        var operationKey = "test-idem-" + suffix;

        // 1. Seed
        await using (var seedDb = new BoutiqueDbContext(options, tenant))
        {
            var category = new Domain.Entities.Catalog.Category { TenantId = tenantId, Name = "Cat-" + suffix };
            var product = new Domain.Entities.Catalog.Product
            {
                TenantId = tenantId,
                Name = "Concurrent " + suffix,
                ProductCode = "PC-" + suffix,
                CategoryId = category.Id,
                GstRate = 18m,
                IsActive = true
            };
            var variant = new Domain.Entities.Catalog.ProductVariant
            {
                Id = variantId,
                TenantId = tenantId,
                ProductId = product.Id,
                Sku = "SKU-" + suffix,
                SellingPrice = 100m,
                IsActive = true
            };
            var stock = new InventoryStock
            {
                TenantId = tenantId,
                ProductVariantId = variant.Id,
                QuantityOnHand = 10
            };
            seedDb.Categories.Add(category);
            seedDb.Products.Add(product);
            seedDb.ProductVariants.Add(variant);
            seedDb.InventoryStocks.Add(stock);
            await seedDb.SaveChangesAsync();
        }

        var command = new CompleteSale_Command
        {
            OperationKey = operationKey,
            Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1 } },
            Payments = new List<CompleteSalePaymentInput> { new() { PaymentMode = Domain.Enums.PaymentMode.Cash, Amount = 118m, CashReceived = 118m } }
        };

        // 2. Fire concurrently (each gets its own DbContext dependencies inside RunHandler)
        var task1 = RunHandler(options, tenant, command);
        var task2 = RunHandler(options, tenant, command);
        var results = await Task.WhenAll(task1, task2);

        // 3. Assert results
        var successCount = results.Count(r => r.IsSuccess);
        Assert.True(successCount >= 1, "At least one request should succeed.");

        // 4. Verify DB state
        await using var verifyDb = new BoutiqueDbContext(options, tenant);
        
        Assert.Equal(1, await verifyDb.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == tenantId));
        Assert.Equal(1, await verifyDb.Invoices.IgnoreQueryFilters().CountAsync(i => i.TenantId == tenantId));
        Assert.Equal(1, await verifyDb.Payments.IgnoreQueryFilters().CountAsync(p => p.TenantId == tenantId));
        Assert.Equal(1, await verifyDb.AuditLogs.IgnoreQueryFilters().CountAsync(a => a.TenantId == tenantId));
        
        var stockAfter = await verifyDb.InventoryStocks.IgnoreQueryFilters().FirstAsync(s => s.TenantId == tenantId && s.ProductVariantId == variantId);
        Assert.Equal(9m, stockAfter.QuantityOnHand); // Started with 10, sold 1
    }

    private async Task<Result<CompleteSale_Response>> RunHandler(
        DbContextOptions<BoutiqueDbContext> options, 
        TenantContext tenant,
        CompleteSale_Command command)
    {
        // Perfect isolation: Each concurrent task gets its own DbContext and instances
        await using var db = new BoutiqueDbContext(options, tenant);
        var userContext = new TestUserContext();
        var invoiceGen = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
        
        var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGen, auditLog, new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6
        return await handler.Handle(command, CancellationToken.None);
    }
}
