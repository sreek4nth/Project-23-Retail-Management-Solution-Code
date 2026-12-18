using BoutiquePOS.Application.Features.Rates;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using CustomerEntity = BoutiquePOS.Domain.Entities.Customer.Customer;
using SupplierEntity = BoutiquePOS.Domain.Entities.Supplier.Supplier;

namespace BoutiquePOS.Tests;

// W1 slice 7b: prices an item was sold and bought at, read from saved records.
public class W1_PriceHistory_Tests
{
    private sealed record World(BoutiqueDbContext Db, TenantContext Tenant, Guid ProductId, Guid VariantId,
        Guid CustomerA, Guid SupplierA, Guid SupplierB);

    // Sales: 2 to customer A (one voided), 1 walk-in. Purchases: a goods receipt from supplier A,
    // a stock entry from supplier B and a stock entry with no supplier. Rolls back.
    private static async Task WithWorld(Func<World, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);

        var t = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(t, "w1-hist-" + t.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = t, Name = "Paints" };
        var product = new Product { TenantId = t, CategoryId = category.Id, Name = "Primer", ProductCode = "PR1", GstRate = 18m };
        var variant = new ProductVariant { TenantId = t, ProductId = product.Id, Sku = "PR1-1L", CostPrice = 50m, SellingPrice = 80m };
        var customer = new CustomerEntity { TenantId = t, Name = "Asha Traders", MobileNumber = "9000000001" };
        var supplierA = new SupplierEntity { TenantId = t, SupplierCode = "SA", Name = "Supplier A", CreatedByUserId = Guid.NewGuid() };
        var supplierB = new SupplierEntity { TenantId = t, SupplierCode = "SB", Name = "Supplier B", CreatedByUserId = Guid.NewGuid() };
        db.AddRange(category, product, variant, customer, supplierA, supplierB);

        void AddSale(Guid? customerId, decimal unitPrice, int daysAgo, bool voided, string invoiceNo)
        {
            var created = DateTime.UtcNow.AddDays(-daysAgo);
            var sale = new Sale
            {
                TenantId = t, CustomerId = customerId, GrandTotal = unitPrice, TaxableTotal = unitPrice, CreatedAt = created,
                VoidedAt = voided ? created.AddMinutes(5) : null,
            };
            db.Sales.Add(sale);
            db.SaleItems.Add(new SaleItem
            {
                TenantId = t, SaleId = sale.Id, ProductVariantId = variant.Id, Quantity = 2m, UnitPrice = unitPrice,
                LineTotal = 2m * unitPrice, GstRate = 18m, CreatedAt = created,
            });
            db.Invoices.Add(new Invoice
            {
                TenantId = t, SaleId = sale.Id, InvoiceNumber = invoiceNo, InvoiceDate = DateOnly.FromDateTime(created),
                GrandTotal = unitPrice, CustomerNameSnapshot = customerId is null ? null : "Asha Traders", CreatedAt = created,
            });
        }
        AddSale(customer.Id, 95m, 3, voided: false, "INV-1");
        AddSale(customer.Id, 70m, 2, voided: true, "INV-2");
        AddSale(null, 100m, 1, voided: false, "INV-3");

        var po = new PurchaseOrder
        {
            TenantId = t, PoNumber = "PO-1", Status = PurchaseOrderStatus.Approved, SupplierId = supplierA.Id,
            OrderDate = DateOnly.FromDateTime(DateTime.UtcNow), CreatedByUserId = Guid.NewGuid(),
        };
        var poLine = new PurchaseOrderLineItem
        {
            TenantId = t, PurchaseOrderId = po.Id, ProductVariantId = variant.Id, OrderedQuantity = 10m, ExpectedCostPrice = 50m, LineTotal = 500m,
        };
        var receipt = new GoodsReceipt
        {
            TenantId = t, PurchaseOrderId = po.Id, ReceiptNumber = "GRN-1",
            ReceivedDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)), ReceivedByUserId = Guid.NewGuid(),
        };
        db.AddRange(po, poLine, receipt);
        db.GoodsReceiptLineItems.Add(new GoodsReceiptLineItem
        {
            TenantId = t, GoodsReceiptId = receipt.Id, PurchaseOrderLineItemId = poLine.Id, ReceivedQuantity = 10m, ActualCostPrice = 48m,
        });
        db.StockEntries.AddRange(
            new StockEntry { TenantId = t, ProductVariantId = variant.Id, Quantity = 6, CostPrice = 52m, SupplierId = supplierB.Id,
                EntryDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)), CreatedByUserId = Guid.NewGuid(), ReferenceNumber = "BILL-7" },
            new StockEntry { TenantId = t, ProductVariantId = variant.Id, Quantity = 1, CostPrice = 55m,
                EntryDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), CreatedByUserId = Guid.NewGuid() });
        await db.SaveChangesAsync();

        await test(new World(db, tenant, product.Id, variant.Id, customer.Id, supplierA.Id, supplierB.Id));
    }

    private static async Task<BoutiquePOS.Application.Common.Result<PriceHistoryDto>> Read(World w, Guid? customerId = null,
        Guid? supplierId = null, TenantContext? tenant = null, Guid? productId = null) =>
        await new PriceHistory_Handler(w.Db, tenant ?? w.Tenant).Handle(new PriceHistory_Query
        {
            ProductId = productId ?? w.ProductId, VariantId = w.VariantId, CustomerId = customerId, SupplierId = supplierId,
        }, default);

    [PostgreSqlC1Fact]
    public Task Sold_prices_are_newest_first_without_voided_sales() => WithWorld(async w =>
    {
        var sold = (await Read(w)).Data!.Sold;
        Assert.Equal(new[] { "INV-3", "INV-1" }, sold.Select(s => s.InvoiceNumber)); // INV-2 was voided
        Assert.Equal(new[] { 100m, 95m }, sold.Select(s => s.UnitPrice));
        Assert.Equal(new[] { "Walk-in", "Asha Traders" }, sold.Select(s => s.CustomerName));
    });

    [PostgreSqlC1Fact]
    public Task Bought_prices_combine_goods_receipts_and_stock_entries_newest_first() => WithWorld(async w =>
    {
        var bought = (await Read(w)).Data!.Bought;
        Assert.Equal(new[] { 55m, 52m, 48m }, bought.Select(b => b.UnitCost));
        Assert.Equal(new[] { "Stock entry", "Stock entry", "Goods receipt" }, bought.Select(b => b.Source));
        Assert.Equal("GRN-1", bought[2].Reference);
        Assert.Equal("Supplier A", bought[2].SupplierName);
        Assert.Null(bought[0].SupplierName);
    });

    [PostgreSqlC1Fact]
    public Task Filters_by_customer_and_supplier() => WithWorld(async w =>
    {
        Assert.Equal(95m, Assert.Single((await Read(w, customerId: w.CustomerA)).Data!.Sold).UnitPrice);
        Assert.Equal(48m, Assert.Single((await Read(w, supplierId: w.SupplierA)).Data!.Bought).UnitCost);
        Assert.Equal(52m, Assert.Single((await Read(w, supplierId: w.SupplierB)).Data!.Bought).UnitCost);
    });

    [PostgreSqlC1Fact]
    public Task Another_company_or_product_gets_not_found() => WithWorld(async w =>
    {
        var other = new TenantContext();
        other.SetTenant(Guid.NewGuid(), "w1-hist-other");
        Assert.Equal("NOT_FOUND", (await Read(w, tenant: other)).Code);
        Assert.Equal("NOT_FOUND", (await Read(w, productId: Guid.NewGuid())).Code);
    });
}
