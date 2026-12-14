using BoutiquePOS.Application.Features.Billing.GetSaleById;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class GetSaleByIdSnapshotPostgresTests
{
    [PostgreSqlC1Fact]
    public async Task Snapshots_RoundTripThroughPostgres_AndSurviveMasterEdits()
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
        tenant.SetTenant(tenantId, "c1-snapshot-test");

        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new BoutiqueDbContext(options, tenant);
        // Never committed: disposing the transaction rolls everything back.
        await using var transaction = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenantId, Name = "SnapCat-" + suffix };
        var product = new Product
        {
            TenantId = tenantId,
            Name = "Original-" + suffix,
            ProductCode = "PC-" + suffix,
            HsnCode = "6109",
            CategoryId = category.Id
        };
        var variant = new ProductVariant
        {
            TenantId = tenantId,
            ProductId = product.Id,
            Sku = "SKU-" + suffix,
            Size = "M",
            Color = "Red",
            SellingPrice = 1000m
        };
        var sale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = Guid.NewGuid(),
            SubTotal = 1000m,
            TaxableTotal = 1000m,
            GstTotal = 50m,
            GrandTotal = 1050m
        };
        sale.Items.Add(new SaleItem
        {
            TenantId = tenantId,
            SaleId = sale.Id,
            ProductVariantId = variant.Id,
            Quantity = 1,
            UnitPrice = 1000m,
            GstRate = 5m,
            TaxableAmount = 1000m,
            GstAmount = 50m,
            LineTotal = 1050m,
            ProductNameSnapshot = "Original-" + suffix,
            ProductCodeSnapshot = "PC-" + suffix,
            SkuSnapshot = "SKU-" + suffix,
            HsnCodeSnapshot = "6109",
            SizeSnapshot = "M",
            ColorSnapshot = "Red"
        });
        sale.Invoice = new Invoice
        {
            TenantId = tenantId,
            SaleId = sale.Id,
            InvoiceNumber = "INV-SNAP-" + suffix,
            InvoiceDate = new DateOnly(2026, 10, 28),
            GrandTotal = 1050m,
            SnapshotCapturedAt = DateTime.UtcNow,
            CustomerNameSnapshot = "Snap Customer",
            CustomerMobileSnapshot = "9999999999",
            CustomerAddressSnapshot = "Snap Address"
        };

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        // Change the masters after the sale was saved.
        product.Name = "Renamed-" + suffix;
        product.ProductCode = "PC-CHANGED-" + suffix;
        product.HsnCode = "0000";
        variant.Sku = "SKU-CHANGED-" + suffix;
        variant.Size = "XL";
        variant.Color = "Blue";
        await db.SaveChangesAsync();

        // Force the next reads to come from Postgres, not from tracked objects.
        db.ChangeTracker.Clear();

        var masterNow = await db.Products.AsNoTracking().SingleAsync(p => p.Id == product.Id);
        Assert.Equal("Renamed-" + suffix, masterNow.Name);

        var result = await new GetSaleById_Handler(db, tenant).Handle(
            new GetSaleById_Query { SaleId = sale.Id }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.True(result.Data!.SnapshotAvailable);
        Assert.Equal("Snap Customer", result.Data.CustomerName);
        Assert.Equal("9999999999", result.Data.CustomerMobile);
        Assert.Equal("Snap Address", result.Data.CustomerAddress);

        var line = Assert.Single(result.Data.Items);
        Assert.Equal("Original-" + suffix, line.ProductName);
        Assert.Equal("SKU-" + suffix, line.Sku);
        Assert.Equal("PC-" + suffix, line.ProductCode);
        Assert.Equal("6109", line.HsnCode);
        Assert.Equal("M", line.Size);
        Assert.Equal("Red", line.Color);
    }
}
