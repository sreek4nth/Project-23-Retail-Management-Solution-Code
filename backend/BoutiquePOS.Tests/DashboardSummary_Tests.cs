using BoutiquePOS.Application.Features.Reports.Dashboard;
using BoutiquePOS.Domain.Entities;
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

public class DashboardSummary_Tests
{
    // W5.1-0a: the summary now reads the user's shop scope; this tenant has no shops, so every record counts.
    private sealed class AnyOwner : ICurrentUserContext
    {
        public Guid UserId { get; } = Guid.NewGuid();
        public string Role => "BoutiqueOwner";
    }

    private static (string Cs, string Suffix) GetConfig()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));

        var builder = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(
            string.Equals("boutiquepos_c1", builder.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");

        return (cs!, Guid.NewGuid().ToString("N")[..8]);
    }

    private static TenantContext NewTenant(Guid tid, string suffix)
    {
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "c4-dash-" + suffix);
        return tenant;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static DateOnly IndiaToday() => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time")));

    [PostgreSqlC1Fact]
    public async Task DashboardSummary_ExcludesVoidedSales_IncludesActiveSales()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        var tenant = NewTenant(tid, suffix);

        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        try
        {
            // Seed tenant
            db.Tenants.Add(new Tenant
            {
                Id = tid,
                Name = "Dash Test " + suffix,
                Slug = "c4-dash-" + suffix,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
            });

            // 1 active customer, 1 active product
            var customer = new Customer
            {
                Id = Guid.NewGuid(),
                TenantId = tid,
                Name = "Dash Cust " + suffix,
                MobileNumber = "99999" + suffix[..5],
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
            };
            db.Customers.Add(customer);

            var category = new Category { Id = Guid.NewGuid(), TenantId = tid, Name = "Cat " + suffix };
            db.Categories.Add(category);

            var product = new Product
            {
                Id = Guid.NewGuid(),
                TenantId = tid,
                Name = "Prod " + suffix,
                CategoryId = category.Id,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
            };
            db.Products.Add(product);

            var variant = new ProductVariant
            {
                Id = Guid.NewGuid(),
                TenantId = tid,
                ProductId = product.Id,
                Sku = "SKU-" + suffix,
                Color = "Blue",
                Size = "M",
                SellingPrice = 100m,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
            };
            db.ProductVariants.Add(variant);

            var stock = new InventoryStock
            {
                TenantId = tid,
                ProductVariantId = variant.Id,
                QuantityOnHand = 10m,
                AverageCost = 50m,
                TotalCostValue = 500m,
                LastUpdatedAt = DateTime.UtcNow,
            };
            db.InventoryStocks.Add(stock);

            // Active sale + invoice
            var activeSale = new Sale
            {
                Id = Guid.NewGuid(),
                TenantId = tid,
                GrandTotal = 200m,
                TaxableTotal = 180m,
                GstTotal = 20m,
                CreatedAt = DateTime.UtcNow,
            };
            db.Sales.Add(activeSale);

            var activeInvoice = new Invoice
            {
                Id = Guid.NewGuid(),
                TenantId = tid,
                SaleId = activeSale.Id,
                InvoiceNumber = "INV-ACT-" + suffix,
                // GAP-W1-025: the dashboard counts "today" by the India date, so the test dates
                // invoices by the India date too (it failed between 00:00 and 05:30 IST).
                InvoiceDate = IndiaToday(),
                GrandTotal = 200m,
                CreatedAt = DateTime.UtcNow,
            };
            db.Invoices.Add(activeInvoice);

            // Voided sale + invoice (must be excluded from dashboard totals)
            var voidedSale = new Sale
            {
                Id = Guid.NewGuid(),
                TenantId = tid,
                GrandTotal = 500m,
                TaxableTotal = 450m,
                GstTotal = 50m,
                VoidedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
            };
            db.Sales.Add(voidedSale);

            var voidedInvoice = new Invoice
            {
                Id = Guid.NewGuid(),
                TenantId = tid,
                SaleId = voidedSale.Id,
                InvoiceNumber = "INV-VOID-" + suffix,
                // GAP-W1-025: the dashboard counts "today" by the India date, so the test dates
                // invoices by the India date too (it failed between 00:00 and 05:30 IST).
                InvoiceDate = IndiaToday(),
                GrandTotal = 500m,
                CreatedAt = DateTime.UtcNow,
            };
            db.Invoices.Add(voidedInvoice);

            await db.SaveChangesAsync();

            // Run handler
            var handler = new GetDashboardSummary_Handler(db, tenant, new AnyOwner());
            var result = await handler.Handle(new GetDashboardSummary_Query(), default);

            Assert.True(result.IsSuccess, result.Error);
            Assert.NotNull(result.Data);

            Assert.Equal(1, result.Data.TotalActiveProducts);
            Assert.Equal(1, result.Data.TotalActiveCustomers);

            // Today's & Month's sales must reflect ONLY active sale (200), NOT voided (500)
            Assert.Equal(200m, result.Data.TodaySales);
            Assert.Equal(1, result.Data.TodayInvoiceCount);
            Assert.Equal(200m, result.Data.MonthSales);
            Assert.Equal(1, result.Data.MonthInvoiceCount);
            Assert.Equal(200m, result.Data.MonthNetSales);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }
}
