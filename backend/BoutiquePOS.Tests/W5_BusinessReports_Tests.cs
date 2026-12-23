using BoutiquePOS.Application.Features.Reports.Business;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W5 slice 2 (W5-02; NR-20; ADM-14, OPS-17). Business reports read posted records with shop / entity / group scope:
//   - shop totals add up to the entity and the group (each record counts once, in its own shop);
//   - a bill made before shops were used counts in the main shop; voided bills and pending returns are left out;
//   - net sales by brand subtract returns at their posted values; margin uses the cost saved on each bill line;
//   - purchases belong to the shop of their "bill posted" row; stock to its place's shop;
//   - a manager sees only granted shops (group view says so), cannot open another shop or entity, and sees no
//     cost without a cost grant; a cashier gets no report; the drill-down lists the documents behind a figure.
// All names, numbers and amounts are SYNTHETIC.
public class W5_BusinessReports_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    [PostgreSqlC1Fact]
    public async Task Reports_add_up_by_shop_entity_and_group_and_respect_who_may_see_what()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w5-2-rep-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var manager = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var cashier = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));
        var start = today.AddDays(-1);   // the test purchase bill is dated by UTC; yesterday-to-today covers it at any hour
        var now = DateTime.UtcNow;
        var sfx = tid.ToString("N")[..6];

        Guid shopA, shopB, shopC, entity1, entity2, brandX, productP1, productP2, supplierId;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            foreach (var (u, name, role) in new[] { (owner, "Demo Owner", UserRole.BoutiqueOwner), (manager, "Demo Manager", UserRole.StoreManager), (cashier, "Demo Cashier", UserRole.Cashier) })
                seed.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = name, Role = role, IsActive = true });
            var e1 = new LegalEntity { TenantId = tid, Name = "Synthetic Entity One" };
            var e2 = new LegalEntity { TenantId = tid, Name = "Synthetic Entity Two" };
            var a = new Shop { TenantId = tid, LegalEntityId = e1.Id, Code = "A1", Name = "Synthetic shop A" };   // main shop (first by code)
            var b = new Shop { TenantId = tid, LegalEntityId = e1.Id, Code = "B1", Name = "Synthetic shop B" };
            var c = new Shop { TenantId = tid, LegalEntityId = e2.Id, Code = "C1", Name = "Synthetic shop C" };
            var godownB = new Godown { TenantId = tid, ShopId = b.Id, Code = "G1", Name = "Synthetic godown B" };
            seed.LegalEntities.AddRange(e1, e2);
            seed.Shops.AddRange(a, b, c);
            seed.Godowns.Add(godownB);
            // The manager may sell and manage stock in shop A only (no cost grant).
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = manager.UserId, ShopId = a.Id, Capability = ShopCapability.ManageStock, GrantedByUserId = owner.UserId });

            var brand = new Brand { TenantId = tid, Name = "Synthetic Brand X " + sfx, IsActive = true };
            var cat1 = new Category { TenantId = tid, Name = "Synthetic emulsions " + sfx };
            var cat2 = new Category { TenantId = tid, Name = "Synthetic tools " + sfx };
            var p1 = new Product { TenantId = tid, CategoryId = cat1.Id, BrandId = brand.Id, Name = "Synthetic emulsion", GstRate = 18m, IsActive = true, ProductCode = "SYN-R1-" + sfx };
            var p2 = new Product { TenantId = tid, CategoryId = cat2.Id, Name = "Synthetic brush", GstRate = 18m, IsActive = true, ProductCode = "SYN-R2-" + sfx };
            var v1 = new ProductVariant { TenantId = tid, ProductId = p1.Id, Sku = "SYN-R1-" + sfx, SellingPrice = 590m, IsActive = true };
            var v2 = new ProductVariant { TenantId = tid, ProductId = p2.Id, Sku = "SYN-R2-" + sfx, SellingPrice = 118m, IsActive = true };
            seed.Brands.Add(brand);
            seed.Categories.AddRange(cat1, cat2);
            seed.Products.AddRange(p1, p2);
            seed.ProductVariants.AddRange(v1, v2);
            seed.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = v1.Id, QuantityOnHand = 15m, AverageCost = 400m, LastUpdatedAt = now });
            seed.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = v2.Id, QuantityOnHand = 3m, AverageCost = 50m, LastUpdatedAt = now });
            seed.LocationStocks.Add(new LocationStock { TenantId = tid, ProductVariantId = v1.Id, LocationKind = StockLocationKind.Shop, LocationId = a.Id, ShopId = a.Id, QuantityOnHand = 10m, LastUpdatedAt = now });
            seed.LocationStocks.Add(new LocationStock { TenantId = tid, ProductVariantId = v1.Id, LocationKind = StockLocationKind.Godown, LocationId = godownB.Id, ShopId = b.Id, QuantityOnHand = 5m, LastUpdatedAt = now });
            seed.LocationStocks.Add(new LocationStock { TenantId = tid, ProductVariantId = v2.Id, LocationKind = StockLocationKind.Shop, LocationId = c.Id, ShopId = c.Id, QuantityOnHand = 3m, LastUpdatedAt = now });

            // Sales (taxable value / cost per unit):
            //   A: 2 x P1 = 1000 (cost 400)          B: 1 x P2 = 500 (no cost saved)       C: 1 x P1 = 500 (cost 400)
            //   no shop (before shops): 1 x P2 = 100 (cost 50) -> counts in the main shop A
            //   A, voided: 5 x P1 = 2500 -> left out
            int n = 0;
            (Sale Sale, SaleItem Item) Bill(Guid? shop, ProductVariant v, decimal qty, decimal taxable, decimal? unitCost, bool voided = false)
            {
                n++;
                var sale = new Sale { TenantId = tid, CashierUserId = cashier.UserId, ShopId = shop, SubTotal = taxable * 1.18m, TaxableTotal = taxable, GstTotal = taxable * 0.18m, GrandTotal = taxable * 1.18m, CreatedAt = now, VoidedAt = voided ? now : null };
                var item = new SaleItem { TenantId = tid, SaleId = sale.Id, ProductVariantId = v.Id, Quantity = qty, UnitPrice = taxable * 1.18m / qty, LineTotal = taxable * 1.18m, TaxableAmount = taxable, GstAmount = taxable * 0.18m, GstRate = 18m, UnitCostSnapshot = unitCost, ProductNameSnapshot = "Synthetic", SkuSnapshot = v.Sku };
                seed.Sales.Add(sale);
                seed.SaleItems.Add(item);
                seed.Invoices.Add(new Invoice { TenantId = tid, SaleId = sale.Id, InvoiceNumber = $"SYN-R-{sfx}-{n:00}", InvoiceDate = today, GrandTotal = sale.GrandTotal, CustomerNameSnapshot = "Synthetic customer" });
                return (sale, item);
            }
            var bill1 = Bill(a.Id, v1, 2m, 1000m, 400m);
            Bill(b.Id, v2, 1m, 500m, null);
            var bill3 = Bill(c.Id, v1, 1m, 500m, 400m);
            Bill(null, v2, 1m, 100m, 50m);
            Bill(a.Id, v1, 5m, 2500m, 400m, voided: true);

            // Returns: 1 x P1 of bill 1, approved, taken at shop A (taxable 500, cost 400); a pending one of bill 3 is left out.
            var r1 = new SaleReturn { TenantId = tid, OriginalSaleId = bill1.Sale.Id, ReturnReason = "Synthetic return", Status = ReturnStatus.Approved, TotalRefundableAmount = 590m, ProcessedByUserId = owner.UserId, ShopId = a.Id, ReturnDate = now };
            seed.SaleReturns.Add(r1);
            seed.SaleReturnItems.Add(new SaleReturnItem { TenantId = tid, SaleReturnId = r1.Id, OriginalSaleItemId = bill1.Item.Id, ProductVariantId = v1.Id, ReturnQuantity = 1m, UnitPrice = 590m, LineTotal = 590m, TaxableAmountSnapshot = 500m, GstAmountSnapshot = 90m, UnitCostSnapshot = 400m });
            var r2 = new SaleReturn { TenantId = tid, OriginalSaleId = bill3.Sale.Id, ReturnReason = "Synthetic pending", Status = ReturnStatus.Pending, TotalRefundableAmount = 590m, ProcessedByUserId = owner.UserId, ShopId = c.Id, ReturnDate = now };
            seed.SaleReturns.Add(r2);
            seed.SaleReturnItems.Add(new SaleReturnItem { TenantId = tid, SaleReturnId = r2.Id, OriginalSaleItemId = bill3.Item.Id, ProductVariantId = v1.Id, ReturnQuantity = 1m, UnitPrice = 590m, LineTotal = 590m, TaxableAmountSnapshot = 500m });

            var supplier = new Supplier { TenantId = tid, SupplierCode = "SYN-S-" + sfx, Name = "Synthetic Supplier", IsActive = true, SupplierType = SupplierType.General, CreatedAt = now };
            seed.Suppliers.Add(supplier);
            await seed.SaveChangesAsync();
            (shopA, shopB, shopC, entity1, entity2, brandX, productP1, productP2, supplierId) = (a.Id, b.Id, c.Id, e1.Id, e2.Id, brand.Id, p1.Id, p2.Id, supplier.Id);
            // A posted purchase received at shop B (its "bill posted" row is stamped with shop B).
            await W4_TestPayables.PostedBillAsync(seed, tid, supplier.Id, 1180m, owner.UserId, shopB, "SYN-PB-" + sfx);
        }
        await using var db = new BoutiqueDbContext(options, tenant);

        async Task<T> Ok<T>(Func<Task<BoutiquePOS.Application.Common.Result<T>>> run)
        {
            db.ChangeTracker.Clear();
            var r = await run();
            Assert.True(r.IsSuccess, r.Error);
            return r.Data!;
        }
        Task<BoutiquePOS.Application.Common.Result<BusinessSummary>> Summary(As who, ReportScopeKind scope, Guid? shop = null, Guid? entity = null, DateOnly? from = null) =>
            new GetBusinessSummary_Handler(db, tenant, who).Handle(new GetBusinessSummary_Query { Scope = scope, ShopId = shop, LegalEntityId = entity, From = from ?? start, To = today }, default);

        // Group = entity one + entity two = shop A + shop B + shop C.
        var group = await Ok(() => Summary(owner, ReportScopeKind.Group));
        Assert.Equal((4, 2100m, 1, 500m, 1600m), (group.Total.Bills, group.Total.SalesTaxable, group.Total.Returns, group.Total.ReturnsTaxable, group.Total.NetTaxable));
        Assert.Equal((1, 1180m), (group.Total.PurchaseBills, group.Total.PurchaseTotal));
        var e1Sum = await Ok(() => Summary(owner, ReportScopeKind.Entity, entity: entity1));
        var e2Sum = await Ok(() => Summary(owner, ReportScopeKind.Entity, entity: entity2));
        var aSum = await Ok(() => Summary(owner, ReportScopeKind.Shop, shop: shopA));
        var bSum = await Ok(() => Summary(owner, ReportScopeKind.Shop, shop: shopB));
        var cSum = await Ok(() => Summary(owner, ReportScopeKind.Shop, shop: shopC));
        Assert.Equal((1100m, 2, 1), (aSum.Total.SalesTaxable, aSum.Total.Bills, aSum.Total.Returns));   // includes the bill with no shop
        Assert.Equal((500m, 0, 1), (bSum.Total.SalesTaxable, bSum.Total.Returns, bSum.Total.PurchaseBills));
        Assert.Equal((500m, 0), (cSum.Total.SalesTaxable, cSum.Total.Returns));                           // the pending return is left out
        Assert.Equal(e1Sum.Total.SalesTaxable, aSum.Total.SalesTaxable + bSum.Total.SalesTaxable);
        Assert.Equal(group.Total.SalesTaxable, e1Sum.Total.SalesTaxable + e2Sum.Total.SalesTaxable);
        Assert.Equal(group.Total.NetTaxable, aSum.Total.NetTaxable + bSum.Total.NetTaxable + cSum.Total.NetTaxable);
        Assert.Equal(0, aSum.Total.PurchaseBills);
        Assert.False(string.IsNullOrWhiteSpace(group.ScopeInfo.DateBasis));
        Assert.Equal(3, group.ScopeInfo.Shops.Count);

        // Net sales by brand, with margin from the saved cost.
        var brands = await Ok(() => new GetItemReport_Handler(db, tenant, owner).Handle(new GetItemReport_Query { Scope = ReportScopeKind.Group, From = start, To = today, Dimension = "brand", SortBy = "value", Top = 10 }, default));
        var x = Assert.Single(brands.Rows, r => r.Key == brandX);
        Assert.Equal((3m, 1m, 2m, 1000m, 800m, 200m), (x.SoldQuantity, x.ReturnedQuantity, x.NetQuantity, x.NetTaxable, x.NetCost!.Value, x.Margin!.Value));
        Assert.Equal(2, x.Bills);
        var none = Assert.Single(brands.Rows, r => r.Key == null);
        Assert.Equal((2m, 600m, 50m, 1), (none.NetQuantity, none.NetTaxable, none.Margin!.Value, none.LinesWithoutCost));
        Assert.Equal(1600m, brands.Total.NetTaxable);

        // Ranked by value, top 1: P1 (net 1000) before P2 (net 600); both are counted in TotalRows.
        var movers = await Ok(() => new GetItemReport_Handler(db, tenant, owner).Handle(new GetItemReport_Query { Scope = ReportScopeKind.Group, From = start, To = today, Dimension = "product", SortBy = "value", Top = 1 }, default));
        Assert.Equal((2, 1, productP1), (movers.TotalRows, movers.Rows.Count, movers.Rows[0].Key!.Value));

        // Purchases belong to shop B.
        var purchB = await Ok(() => new GetPurchaseReport_Handler(db, tenant, owner).Handle(new GetPurchaseReport_Query { Scope = ReportScopeKind.Shop, ShopId = shopB, From = start, To = today }, default));
        Assert.Equal((supplierId, 1180m), (Assert.Single(purchB.Rows).SupplierId, purchB.Total.Total));
        var purchA = await Ok(() => new GetPurchaseReport_Handler(db, tenant, owner).Handle(new GetPurchaseReport_Query { Scope = ReportScopeKind.Shop, ShopId = shopA, From = start, To = today }, default));
        Assert.Empty(purchA.Rows);

        // Stock now: each place once; entity one = shop A floor + godown of shop B.
        var stockGroup = await Ok(() => new GetStockReport_Handler(db, tenant, owner).Handle(new GetStockReport_Query { Scope = ReportScopeKind.Group, Dimension = "place" }, default));
        Assert.Equal((3, 18m, 6150m), (stockGroup.Rows.Count, stockGroup.Total.Quantity, stockGroup.Total.Value!.Value));
        var stockE1 = await Ok(() => new GetStockReport_Handler(db, tenant, owner).Handle(new GetStockReport_Query { Scope = ReportScopeKind.Entity, LegalEntityId = entity1, Dimension = "place" }, default));
        Assert.Equal((2, 15m), (stockE1.Rows.Count, stockE1.Total.Quantity));

        // Drill-down: the bills behind brand X, and the purchase bill.
        var docs = await Ok(() => new GetReportDocuments_Handler(db, tenant, owner).Handle(new GetReportDocuments_Query { Scope = ReportScopeKind.Group, From = start, To = today, Kind = "sales", BrandId = brandX }, default));
        Assert.Equal((2, 2), (docs.TotalCount, docs.Rows.Count));
        var noBrandDocs = await Ok(() => new GetReportDocuments_Handler(db, tenant, owner).Handle(new GetReportDocuments_Query { Scope = ReportScopeKind.Group, From = start, To = today, Kind = "sales", BrandId = Guid.Empty }, default));
        Assert.Equal(2, noBrandDocs.TotalCount);
        var returnDocs = await Ok(() => new GetReportDocuments_Handler(db, tenant, owner).Handle(new GetReportDocuments_Query { Scope = ReportScopeKind.Shop, ShopId = shopA, From = start, To = today, Kind = "returns" }, default));
        Assert.Equal((1, 500m, 590m), (returnDocs.TotalCount, returnDocs.Rows[0].Taxable, returnDocs.Rows[0].Total));
        var purchaseDocs = await Ok(() => new GetReportDocuments_Handler(db, tenant, owner).Handle(new GetReportDocuments_Query { Scope = ReportScopeKind.Group, From = start, To = today, Kind = "purchases", SupplierId = supplierId }, default));
        Assert.Equal((1, shopB), (purchaseDocs.TotalCount, purchaseDocs.Rows[0].ShopId!.Value));

        // A manager: only shop A, the group view says so, no cost; other shops and entities are refused.
        var mgrGroup = await Ok(() => Summary(manager, ReportScopeKind.Group));
        Assert.True(mgrGroup.ScopeInfo.OnlyYourShops);
        Assert.Equal((1100m, 1), (mgrGroup.Total.SalesTaxable, mgrGroup.ScopeInfo.Shops.Count));
        db.ChangeTracker.Clear();
        Assert.Equal(BusinessReportErrors.Forbidden, (await Summary(manager, ReportScopeKind.Shop, shop: shopB)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(BusinessReportErrors.Forbidden, (await Summary(manager, ReportScopeKind.Entity, entity: entity2)).Code);
        var mgrBrands = await Ok(() => new GetItemReport_Handler(db, tenant, manager).Handle(new GetItemReport_Query { Scope = ReportScopeKind.Group, From = start, To = today, Dimension = "brand", SortBy = "quantity", Top = 10 }, default));
        Assert.All(mgrBrands.Rows, r => Assert.Null(r.NetCost));
        Assert.False(mgrBrands.ScopeInfo.CostShown);
        db.ChangeTracker.Clear();
        Assert.Equal(BusinessReportErrors.Forbidden, (await new GetItemReport_Handler(db, tenant, manager).Handle(new GetItemReport_Query { Scope = ReportScopeKind.Group, From = start, To = today, Dimension = "brand", SortBy = "margin" }, default)).Code);
        var mgrStock = await Ok(() => new GetStockReport_Handler(db, tenant, manager).Handle(new GetStockReport_Query { Scope = ReportScopeKind.Group, Dimension = "place" }, default));
        Assert.Equal((10m, (decimal?)null), (mgrStock.Total.Quantity, mgrStock.Total.Value));

        // A cashier gets no report; bad ranges are refused.
        db.ChangeTracker.Clear();
        Assert.Equal(BusinessReportErrors.Forbidden, (await Summary(cashier, ReportScopeKind.Group)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(BusinessReportErrors.Invalid, (await Summary(owner, ReportScopeKind.Group, from: today.AddDays(1))).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(BusinessReportErrors.Invalid, (await Summary(owner, ReportScopeKind.Group, from: today.AddDays(-100))).Code);   // daily view: 62 days at most
        db.ChangeTracker.Clear();
        Assert.Equal(BusinessReportErrors.Invalid, (await Summary(owner, ReportScopeKind.Shop)).Code);                               // a shop must be chosen
        _ = productP2;
    }
}
