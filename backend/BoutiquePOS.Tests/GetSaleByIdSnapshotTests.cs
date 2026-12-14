using BoutiquePOS.Application.Features.Billing.GetSaleById;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class GetSaleByIdSnapshotTests
{
    private const string Unavailable = "Snapshot unavailable";

    private static (BoutiqueDbContext Db, TenantContext Tenant) CreateContext(string dbName, Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "test-slug");
        return (new BoutiqueDbContext(options, tenant), tenant);
    }

    private sealed record Seeded(Guid SaleId, Guid ProductId, Guid VariantId);

    private static async Task<Seeded> SeedSaleAsync(
        BoutiqueDbContext db, Guid tenantId, bool withSnapshots)
    {
        var product = new Product
        {
            TenantId = tenantId,
            Name = "Original Name",
            ProductCode = "PC-001",
            HsnCode = "6109",
            CategoryId = Guid.NewGuid()
        };
        var variant = new ProductVariant
        {
            TenantId = tenantId,
            ProductId = product.Id,
            Sku = "SKU-ORIGINAL",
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
        var item = new SaleItem
        {
            TenantId = tenantId,
            SaleId = sale.Id,
            ProductVariantId = variant.Id,
            Quantity = 1,
            UnitPrice = 1000m,
            GstRate = 5m,
            TaxableAmount = 1000m,
            GstAmount = 50m,
            LineTotal = 1050m
        };
        var invoice = new Invoice
        {
            TenantId = tenantId,
            SaleId = sale.Id,
            InvoiceNumber = "INV-TEST-0001",
            InvoiceDate = new DateOnly(2026, 10, 28),
            GrandTotal = 1050m
        };

        if (withSnapshots)
        {
            item.ProductNameSnapshot = "Original Name";
            item.ProductCodeSnapshot = "PC-001";
            item.SkuSnapshot = "SKU-ORIGINAL";
            item.HsnCodeSnapshot = "6109";
            item.SizeSnapshot = "M";
            item.ColorSnapshot = "Red";
            invoice.SnapshotCapturedAt = DateTime.UtcNow;
            invoice.CustomerNameSnapshot = "Original Customer";
            invoice.CustomerMobileSnapshot = "9999999999";
            invoice.CustomerAddressSnapshot = "Original Address";
        }

        sale.Items.Add(item);
        sale.Invoice = invoice;

        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        return new Seeded(sale.Id, product.Id, variant.Id);
    }

    [Fact]
    public async Task SavedSnapshots_SurviveLaterEditsToProductAndVariantMasters()
    {
        var tenantId = Guid.NewGuid();
        var dbName = Guid.NewGuid().ToString();

        Seeded seeded;
        var (seedDb, _) = CreateContext(dbName, tenantId);
        using (seedDb)
        {
            seeded = await SeedSaleAsync(seedDb, tenantId, withSnapshots: true);
        }

        var (editDb, _) = CreateContext(dbName, tenantId);
        using (editDb)
        {
            var product = await editDb.Products.FirstAsync(p => p.Id == seeded.ProductId);
            var variant = await editDb.ProductVariants.FirstAsync(v => v.Id == seeded.VariantId);
            product.Name = "Renamed Product";
            product.ProductCode = "PC-999";
            product.HsnCode = "0000";
            variant.Sku = "SKU-CHANGED";
            variant.Size = "XL";
            variant.Color = "Blue";
            await editDb.SaveChangesAsync();
        }

        var (readDb, readTenant) = CreateContext(dbName, tenantId);
        using (readDb)
        {
            var handler = new GetSaleById_Handler(readDb, readTenant);
            var result = await handler.Handle(
                new GetSaleById_Query { SaleId = seeded.SaleId }, CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.True(result.Data!.SnapshotAvailable);
            Assert.Equal("Original Customer", result.Data.CustomerName);
            Assert.Equal("9999999999", result.Data.CustomerMobile);
            Assert.Equal("Original Address", result.Data.CustomerAddress);

            var line = Assert.Single(result.Data.Items);
            Assert.Equal("Original Name", line.ProductName);
            Assert.Equal("SKU-ORIGINAL", line.Sku);
            Assert.Equal("PC-001", line.ProductCode);
            Assert.Equal("6109", line.HsnCode);
            Assert.Equal("M", line.Size);
            Assert.Equal("Red", line.Color);
        }
    }

    [Fact]
    public async Task InvoiceWithoutSnapshots_ReportsSnapshotUnavailable()
    {
        var tenantId = Guid.NewGuid();
        var dbName = Guid.NewGuid().ToString();
        var (db, tenant) = CreateContext(dbName, tenantId);
        using (db)
        {
            var seeded = await SeedSaleAsync(db, tenantId, withSnapshots: false);

            var handler = new GetSaleById_Handler(db, tenant);
            var result = await handler.Handle(
                new GetSaleById_Query { SaleId = seeded.SaleId }, CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.False(result.Data!.SnapshotAvailable);
            Assert.Null(result.Data.CustomerName);
            Assert.Null(result.Data.CustomerMobile);
            Assert.Null(result.Data.CustomerAddress);
        }
    }

    [Fact]
    public async Task MissingItemSnapshots_ReturnPlaceholder_NotCurrentMasterValues()
    {
        var tenantId = Guid.NewGuid();
        var dbName = Guid.NewGuid().ToString();
        var (db, tenant) = CreateContext(dbName, tenantId);
        using (db)
        {
            // Product and variant masters exist with real values, but the sale line has no snapshots.
            var seeded = await SeedSaleAsync(db, tenantId, withSnapshots: false);

            var handler = new GetSaleById_Handler(db, tenant);
            var result = await handler.Handle(
                new GetSaleById_Query { SaleId = seeded.SaleId }, CancellationToken.None);

            Assert.True(result.IsSuccess);
            var line = Assert.Single(result.Data!.Items);
            Assert.Equal(Unavailable, line.ProductName);
            Assert.Equal(Unavailable, line.Sku);
            Assert.Null(line.ProductCode);
            Assert.Null(line.HsnCode);
            Assert.Null(line.Size);
            Assert.Null(line.Color);
        }
    }

    [Fact]
    public async Task SaleFromAnotherTenant_IsNotReturned()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var dbName = Guid.NewGuid().ToString();

        Seeded seeded;
        var (dbB, tenantCtxB) = CreateContext(dbName, tenantB);
        using (dbB)
        {
            seeded = await SeedSaleAsync(dbB, tenantB, withSnapshots: true);

            // Control: the owning tenant can read its own sale.
            var ownerResult = await new GetSaleById_Handler(dbB, tenantCtxB).Handle(
                new GetSaleById_Query { SaleId = seeded.SaleId }, CancellationToken.None);
            Assert.True(ownerResult.IsSuccess);
        }

        var (dbA, tenantCtxA) = CreateContext(dbName, tenantA);
        using (dbA)
        {
            var result = await new GetSaleById_Handler(dbA, tenantCtxA).Handle(
                new GetSaleById_Query { SaleId = seeded.SaleId }, CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal("Sale not found.", result.Error);
        }
    }
}
