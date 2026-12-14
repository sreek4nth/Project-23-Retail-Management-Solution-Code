using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.GstInvoice.Get;
using BoutiquePOS.Domain.Entities.Tax;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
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

public class CompleteSaleSnapshotPostgresTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_CapturesItemAndCustomerSnapshots_AtPostingTime()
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
        tenant.SetTenant(tenantId, "c1-snap-capture-" + suffix);

        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new BoutiqueDbContext(options, tenant);
        // Rollback transaction ensures zero rows remain in PostgreSQL after the test.
        await using var transaction = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenantId, Name = "Cat-" + suffix };
        var product = new Product
        {
            TenantId = tenantId,
            Name = "Captured Product " + suffix,
            ProductCode = "PC-CAP-" + suffix,
            HsnCode = "6109",
            CategoryId = category.Id,
            GstRate = 5m,
            IsActive = true
        };
        var variant = new ProductVariant
        {
            TenantId = tenantId,
            ProductId = product.Id,
            Sku = "SKU-CAP-" + suffix,
            Size = "M",
            Color = "Emerald",
            SellingPrice = 500m,
            IsActive = true
        };
        var stock = new InventoryStock
        {
            TenantId = tenantId,
            ProductVariantId = variant.Id,
            QuantityOnHand = 10,
            LastUpdatedAt = DateTime.UtcNow
        };
        var customer = new Customer
        {
            TenantId = tenantId,
            Name = "Snapshot Customer " + suffix,
            MobileNumber = "9876543210",
            Address = "42 Boutique Lane, Kerala"
        };

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(stock);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var userContext = new TestUserContext();
        var invoiceGenerator = new InvoiceNumberGenerator(db, tenant);
var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGenerator, auditLog, new StoreCreditService(db));
await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6
        var command = new CompleteSale_Command
        {
            CustomerId = customer.Id,
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = variant.Id, Quantity = 2 }
            },
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 1050m, CashReceived = 1050m }
            }
        };

        var result = await handler.Handle(command, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        // Verify the database rows directly inside the active transaction
        var savedItem = await db.SaleItems
            .FirstOrDefaultAsync(si => si.SaleId == result.Data!.SaleId && si.ProductVariantId == variant.Id);

        Assert.NotNull(savedItem);
        Assert.Equal("Captured Product " + suffix, savedItem.ProductNameSnapshot);
        Assert.Equal("PC-CAP-" + suffix, savedItem.ProductCodeSnapshot);
        Assert.Equal("SKU-CAP-" + suffix, savedItem.SkuSnapshot);
        Assert.Equal("6109", savedItem.HsnCodeSnapshot);
        Assert.Equal("M", savedItem.SizeSnapshot);
        Assert.Equal("Emerald", savedItem.ColorSnapshot);

        var savedInvoice = await db.Invoices
            .FirstOrDefaultAsync(inv => inv.SaleId == result.Data!.SaleId);

        Assert.NotNull(savedInvoice);
        Assert.NotNull(savedInvoice.SnapshotCapturedAt);
        Assert.Equal("Snapshot Customer " + suffix, savedInvoice.CustomerNameSnapshot);
        Assert.Equal("9876543210", savedInvoice.CustomerMobileSnapshot);
        Assert.Equal("42 Boutique Lane, Kerala", savedInvoice.CustomerAddressSnapshot);

        // An invoice posted without GST configuration must still be readable.
        var gstInvoiceHandler = new GetGstInvoice_Handler(db, tenant);
        var noConfigInvoice = await gstInvoiceHandler.Handle(
            new GetGstInvoice_Query { SaleId = result.Data!.SaleId },
            CancellationToken.None);

        Assert.True(noConfigInvoice.IsSuccess, noConfigInvoice.Error);
        Assert.Null(noConfigInvoice.Data!.GstType);
        Assert.Equal(string.Empty, noConfigInvoice.Data.SupplierGstin);
        Assert.Equal("Captured Product " + suffix, noConfigInvoice.Data.Items.Single().ProductName);
        Assert.Equal("6109", noConfigInvoice.Data.Items.Single().HsnCode);

        // Post a second sale with a GST configuration snapshot.
        var gstConfig = new GstConfiguration
        {
            TenantId = tenantId,
            GstRegistrationNumber = "GSTOLD" + suffix,
            LegalBusinessName = "Original Boutique " + suffix,
            IsInterStateEnabled = true,
            DefaultGstType = GstType.Intrastate,
            IsActive = true,
            CreatedByUserId = userContext.UserId
        };
        db.GstConfigurations.Add(gstConfig);

        product.Name = "Updated Product " + suffix;
        product.HsnCode = "6203";
        await db.SaveChangesAsync();

        var secondSale = await handler.Handle(command, CancellationToken.None);
        Assert.True(secondSale.IsSuccess, secondSale.Error);

        var secondInvoice = await db.Invoices
            .FirstOrDefaultAsync(inv => inv.SaleId == secondSale.Data!.SaleId);
        Assert.NotNull(secondInvoice);
        Assert.Equal(GstType.Intrastate, secondInvoice.GstTypeSnapshot);
        Assert.Equal("GSTOLD" + suffix, secondInvoice.SupplierGstinSnapshot);

        // Replace the active GST configuration and alter the current product master.
        gstConfig.IsActive = false;
        var replacementConfig = new GstConfiguration
        {
            TenantId = tenantId,
            GstRegistrationNumber = "GSTNEW" + suffix,
            LegalBusinessName = "Replacement Boutique " + suffix,
            IsInterStateEnabled = true,
            DefaultGstType = GstType.Interstate,
            IsActive = true,
            CreatedByUserId = userContext.UserId
        };
        db.GstConfigurations.Add(replacementConfig);
        product.Name = "Current Product " + suffix;
        product.HsnCode = "9999";
        await db.SaveChangesAsync();

        var historicalInvoice = await gstInvoiceHandler.Handle(
            new GetGstInvoice_Query { SaleId = secondSale.Data!.SaleId },
            CancellationToken.None);

        Assert.True(historicalInvoice.IsSuccess, historicalInvoice.Error);
        Assert.Equal("Intrastate", historicalInvoice.Data!.GstType);
        Assert.Equal("GSTOLD" + suffix, historicalInvoice.Data.SupplierGstin);
        Assert.Equal("Original Boutique " + suffix, historicalInvoice.Data.LegalBusinessName);
        Assert.Equal("Updated Product " + suffix, historicalInvoice.Data.Items.Single().ProductName);
        Assert.Equal("6203", historicalInvoice.Data.Items.Single().HsnCode);
        Assert.Equal(
            historicalInvoice.Data.Items.Single().TotalGstAmount,
            historicalInvoice.Data.Items.Single().CgstAmount +
            historicalInvoice.Data.Items.Single().SgstAmount);

        // Disposing transaction rolls back all rows.
    }
}
