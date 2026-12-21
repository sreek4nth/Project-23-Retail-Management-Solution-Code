using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Billing.ProductSearch;
using BoutiquePOS.Application.Features.GstInvoice.Get;
using BoutiquePOS.Application.Features.Reports.Sales;
using BoutiquePOS.Domain.Entities.Catalog;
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

// W2 slice 1: billing integrity.
//   GAP-W0-001 exact barcode resolution for the scanner.
//   GAP-W0-005 a ₹2,400 tax-inclusive sale is ₹2,400 on the posted invoice, the GST invoice/receipt and the sales report.
//   GAP-W0-006 the GST invoice/receipt carries the real posting time.
public class W2_BillingIntegrity_Tests
{
    private sealed class TestUser : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private static string Cs()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1",
            new NpgsqlConnectionStringBuilder(cs).Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return cs!;
    }

    private static TenantContext NewTenant(string label)
    {
        var tid = Guid.NewGuid();
        var t = new TenantContext();
        t.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        return t;
    }

    private static (Product product, ProductVariant variant) AddItem(BoutiqueDbContext db, Guid tenantId, Category category,
        string name, string sku, string barcode, decimal price, bool taxInclusive, decimal gstRate)
    {
        var product = new Product
        {
            TenantId = tenantId, Name = name, ProductCode = "PC-" + sku, HsnCode = "3209",
            CategoryId = category.Id, GstRate = gstRate, IsTaxInclusive = taxInclusive, IsActive = true,
        };
        var variant = new ProductVariant
        {
            TenantId = tenantId, ProductId = product.Id, Sku = sku, SellingPrice = price, IsActive = true,
        };
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.ProductVariantBarcodes.Add(new ProductVariantBarcode { TenantId = tenantId, ProductVariantId = variant.Id, Barcode = barcode });
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tenantId, ProductVariantId = variant.Id, QuantityOnHand = 10, LastUpdatedAt = DateTime.UtcNow,
        });
        return (product, variant);
    }

    [PostgreSqlC1Fact]
    public async Task Scanner_lookup_returns_only_the_exact_code_never_a_partial_match()
    {
        var tenant = NewTenant("w2-scan");
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenant.TenantId, Name = "Paints" };
        db.Categories.Add(category);
        // The W0 case: the shorter code is the start of the longer one.
        var (_, putty) = AddItem(db, tenant.TenantId, category, "Wall putty 5 kg", "W0-PUTTY", "8901000001001", 450m, true, 18m);
        var (_, acrylic) = AddItem(db, tenant.TenantId, category, "Acrylic emulsion 1 L", "W0-ACRYL", "89010000010019", 600m, true, 18m);
        await db.SaveChangesAsync();

        var handler = new SearchSellableProducts_Handler(db, tenant);

        var exact = await handler.Handle(new SearchSellableProducts_Query { SearchTerm = " 8901000001001 ", ExactCode = true }, default);
        Assert.Equal(new[] { putty.Id }, exact.Data!.Select(r => r.ProductVariantId).ToArray());

        var exactLong = await handler.Handle(new SearchSellableProducts_Query { SearchTerm = "89010000010019", ExactCode = true }, default);
        Assert.Equal(new[] { acrylic.Id }, exactLong.Data!.Select(r => r.ProductVariantId).ToArray());

        // SKU is an exact code too (case-insensitive).
        var bySku = await handler.Handle(new SearchSellableProducts_Query { SearchTerm = "w0-acryl", ExactCode = true }, default);
        Assert.Equal(new[] { acrylic.Id }, bySku.Data!.Select(r => r.ProductVariantId).ToArray());

        // A partial code finds nothing on the scanner path, and an empty code finds nothing.
        Assert.Empty((await handler.Handle(new SearchSellableProducts_Query { SearchTerm = "890100000", ExactCode = true }, default)).Data!);
        Assert.Empty((await handler.Handle(new SearchSellableProducts_Query { SearchTerm = "  ", ExactCode = true }, default)).Data!);

        // The normal (typed) search still finds partial matches, exact first.
        var typed = await handler.Handle(new SearchSellableProducts_Query { SearchTerm = "8901000001001" }, default);
        Assert.Equal(putty.Id, typed.Data!.First().ProductVariantId);
        Assert.Equal(2, typed.Data!.Count);
    }

    [PostgreSqlC1Fact]
    public async Task Tax_inclusive_2400_sale_is_2400_on_invoice_receipt_and_sales_report_with_posting_time()
    {
        var tenant = NewTenant("w2-2400");
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenant.TenantId, Name = "Paints" };
        db.Categories.Add(category);
        var (_, emulsion) = AddItem(db, tenant.TenantId, category, "Interior emulsion 4 L", "EMUL-4L", "8901000002002", 2400m, true, 18m);
        await db.SaveChangesAsync();

        var user = new TestUser();
        var handler = new CompleteSale_Handler(db, tenant, user, new InvoiceNumberGenerator(db, tenant),
            new AuditLogService(db, tenant, user, new HttpContextAccessor()), new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId);

        var before = DateTime.UtcNow.AddMinutes(-1);
        var sale = await handler.Handle(new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = emulsion.Id, Quantity = 1 } },
            Payments = new List<CompleteSalePaymentInput> { new() { PaymentMode = PaymentMode.Cash, Amount = 2400m, CashReceived = 2400m } },
        }, default);
        Assert.True(sale.IsSuccess, sale.Error);
        Assert.Equal(2400m, sale.Data!.GrandTotal);

        // Posted invoice.
        var invoice = await db.Invoices.AsNoTracking().SingleAsync(i => i.SaleId == sale.Data!.SaleId);
        Assert.Equal(2400m, invoice.GrandTotal);

        // GST invoice / receipt data: same total, tax split adds back to it, real posting time.
        var gst = await new GetGstInvoice_Handler(db, tenant).Handle(new GetGstInvoice_Query { SaleId = sale.Data!.SaleId }, default);
        Assert.True(gst.IsSuccess, gst.Error);
        Assert.Equal(2400m, gst.Data!.GrandTotal);
        Assert.Equal(2400m, gst.Data!.TaxableTotal + gst.Data!.TotalGst);
        Assert.True(gst.Data!.TotalGst > 0m);
        Assert.Equal(DateTimeKind.Utc, gst.Data!.PostedAt.Kind);
        Assert.InRange(gst.Data!.PostedAt, before, DateTime.UtcNow.AddMinutes(1));

        // Sales report for the invoice date: same gross amount.
        var report = await new GetSalesReport_Handler(db, tenant).Handle(
            new GetSalesReport_Query(invoice.InvoiceDate.AddDays(-1), invoice.InvoiceDate.AddDays(1), "Daily"), default);
        Assert.True(report.IsSuccess, report.Error);
        Assert.Equal(1, report.Data!.InvoiceCount);
        Assert.Equal(2400m, report.Data!.GrossRevenue);
    }
}
