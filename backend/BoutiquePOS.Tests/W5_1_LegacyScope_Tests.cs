using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.AuditLog.GetLogs;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Customers.GetPurchaseHistory;
using BoutiquePOS.Application.Features.Customers.GetSpendingSummary;
using BoutiquePOS.Application.Features.Inventory.GetInventoryLedger;
using BoutiquePOS.Application.Features.Inventory.GetInventoryValuation;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Reports.Dashboard;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Audit;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W5.1-0a (GAP-W5-001, W5 review 6.3). The older C4 screens and APIs that read the whole business must not show a
// shop-limited user anything outside their shops. Checked on the server:
//   - dashboard summary and customer purchase history / spending: only the user's shops (a bill from before shops
//     counts in the main shop), and the dashboard says so;
//   - daily reconciliation, stock ledger, stock valuation and audit log (no shop on their records): refused with
//     "outside_your_shops" unless the user may see every shop (valuation also needs cost);
//   - looking up a bill by its operation key: refused for a bill of another shop;
//   - a business with no shops (single store) keeps the C4 behaviour.
// All names, numbers and amounts are SYNTHETIC.
public class W5_1_LegacyScope_Tests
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
    public async Task Legacy_whole_business_screens_follow_the_users_shops()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w51-0a-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var managerB = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var managerA = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var cashierB = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        var sfx = tid.ToString("N")[..6];
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time")));

        Guid customerId, saleA, saleB;
        string keyA = "w51-key-a-" + sfx, keyB = "w51-key-b-" + sfx;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            foreach (var (u, name, role) in new[] { (owner, "Demo Owner", UserRole.BoutiqueOwner), (managerB, "Demo Manager B", UserRole.StoreManager), (managerA, "Demo Manager A", UserRole.StoreManager), (cashierB, "Demo Cashier B", UserRole.Cashier) })
                seed.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = name, Role = role, IsActive = true });
            var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Entity" };
            var a = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "A1", Name = "Synthetic shop A" };   // main shop
            var b = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "B1", Name = "Synthetic shop B" };
            seed.LegalEntities.Add(entity);
            seed.Shops.AddRange(a, b);
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = managerB.UserId, ShopId = b.Id, Capability = ShopCapability.ViewCost, GrantedByUserId = owner.UserId });
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = managerA.UserId, ShopId = a.Id, Capability = ShopCapability.ManageStock, GrantedByUserId = owner.UserId });
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = cashierB.UserId, ShopId = b.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId });

            var customer = new Customer { TenantId = tid, Name = "Synthetic Customer", MobileNumber = "9" + Random.Shared.Next(100000000, 999999999) };
            seed.Customers.Add(customer);
            var category = new Category { TenantId = tid, Name = "Synthetic category " + sfx };
            seed.Categories.Add(category);
            var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic item", GstRate = 18m, IsActive = true, ProductCode = "SYN-L-" + sfx };
            var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SYN-L-" + sfx, SellingPrice = 118m, CostPrice = 50m, IsActive = true };
            seed.Products.Add(product);
            seed.ProductVariants.Add(variant);
            seed.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 4m, AverageCost = 50m, LastUpdatedAt = now });
            seed.InventoryLedger.Add(new InventoryLedger { TenantId = tid, ProductVariantId = variant.Id, MovementType = MovementType.StockEntry, ReferenceId = Guid.NewGuid(), QuantityBefore = 0m, QuantityChange = 4m, QuantityAfter = 4m, Reason = "Synthetic", CreatedByUserId = owner.UserId, OccurredAt = now });
            seed.AuditLogs.Add(new AuditLog { TenantId = tid, UserId = owner.UserId, UserRole = "BoutiqueOwner", Action = AuditAction.InvoiceGenerated, EntityType = "Sale", Description = "Synthetic", OccurredAt = now });

            int n = 0;
            Sale Bill(Guid? shop, decimal total)
            {
                n++;
                var sale = new Sale { TenantId = tid, CashierUserId = owner.UserId, CustomerId = customer.Id, ShopId = shop, SubTotal = total, TaxableTotal = total / 1.18m, GstTotal = total - total / 1.18m, GrandTotal = total, CreatedAt = now };
                seed.Sales.Add(sale);
                seed.Invoices.Add(new Invoice { TenantId = tid, SaleId = sale.Id, InvoiceNumber = $"SYN-L-{sfx}-{n}", InvoiceDate = today, GrandTotal = total, CustomerNameSnapshot = "Synthetic Customer" });
                return sale;
            }
            var billA = Bill(a.Id, 100m);
            var billB = Bill(b.Id, 200m);
            Bill(null, 400m);   // made before shops: counts in the main shop A
            // An approved return of bill A at shop A.
            seed.SaleReturns.Add(new SaleReturn { TenantId = tid, OriginalSaleId = billA.Id, ReturnReason = "Synthetic", Status = ReturnStatus.Approved, TotalRefundableAmount = 10m, ProcessedByUserId = owner.UserId, ShopId = a.Id, ReturnDate = now });
            seed.PostedOperations.Add(new PostedOperation { TenantId = tid, OperationKey = keyA, OperationType = "Sale", RequestFingerprint = "x", ResponseJson = JsonSerializer.Serialize(new { SaleId = billA.Id, InvoiceNumber = "SYN-A" }) });
            seed.PostedOperations.Add(new PostedOperation { TenantId = tid, OperationKey = keyB, OperationType = "Sale", RequestFingerprint = "x", ResponseJson = JsonSerializer.Serialize(new { SaleId = billB.Id, InvoiceNumber = "SYN-B" }) });
            await seed.SaveChangesAsync();
            (customerId, saleA, saleB) = (customer.Id, billA.Id, billB.Id);
        }

        await using var db = new BoutiqueDbContext(options, tenant);

        // Dashboard: the owner sees every shop; manager B only shop B; manager A shop A and the bill from before shops.
        async Task<DashboardSummaryResponse> Dash(As who)
        {
            db.ChangeTracker.Clear();
            var r = await new GetDashboardSummary_Handler(db, tenant, who).Handle(new GetDashboardSummary_Query(), default);
            Assert.True(r.IsSuccess, r.Error);
            return r.Data!;
        }
        var all = await Dash(owner);
        Assert.Equal(3, all.MonthInvoiceCount);
        Assert.Equal(700m, all.MonthSales);
        Assert.Equal(1, all.MonthReturnCount);
        Assert.False(all.LimitedToYourShops);
        var onlyB = await Dash(managerB);
        Assert.Equal(1, onlyB.MonthInvoiceCount);
        Assert.Equal(200m, onlyB.MonthSales);
        Assert.Equal(0, onlyB.MonthReturnCount);
        Assert.True(onlyB.LimitedToYourShops);
        var onlyA = await Dash(managerA);
        Assert.Equal(2, onlyA.MonthInvoiceCount);
        Assert.Equal(500m, onlyA.MonthSales);
        Assert.Equal(1, onlyA.MonthReturnCount);
        var cashier = await Dash(cashierB);
        Assert.Equal(200m, cashier.TodaySales);

        // Customer purchase history and spending: only the bills of the user's shops.
        db.ChangeTracker.Clear();
        var hist = await new Customer_GetPurchaseHistory_Handler(db, tenant, managerB).Handle(new Customer_GetPurchaseHistory_Query { CustomerId = customerId }, default);
        Assert.True(hist.IsSuccess, hist.Error);
        Assert.Equal(new[] { saleB }, hist.Data!.Select(h => h.SaleId).ToArray());
        db.ChangeTracker.Clear();
        var spendB = await new Customer_GetSpendingSummary_Handler(db, tenant, managerB).Handle(new Customer_GetSpendingSummary_Query { CustomerId = customerId }, default);
        Assert.Equal(200m, spendB.Data!.TotalSpend);
        db.ChangeTracker.Clear();
        var spendAll = await new Customer_GetSpendingSummary_Handler(db, tenant, owner).Handle(new Customer_GetSpendingSummary_Query { CustomerId = customerId }, default);
        Assert.Equal(700m, spendAll.Data!.TotalSpend);

        // Screens whose records have no shop: refused for a shop user, allowed for the owner.
        var service = new DailyReconciliationService(db, tenant);
        foreach (var who in new[] { managerB, cashierB })
        {
            db.ChangeTracker.Clear();
            var rec = await new GetDailyReconciliation_Handler(service, db, tenant, who).Handle(new GetDailyReconciliation_Query { BusinessDate = today, StoreId = Guid.NewGuid() }, default);
            Assert.False(rec.IsSuccess);
            Assert.Equal(LegacyReportScope.OutsideYourShops, rec.Code);
        }
        db.ChangeTracker.Clear();
        Assert.True((await new GetDailyReconciliation_Handler(service, db, tenant, owner).Handle(new GetDailyReconciliation_Query { BusinessDate = today, StoreId = Guid.NewGuid() }, default)).IsSuccess);

        db.ChangeTracker.Clear();
        var ledgerDenied = await new GetInventoryLedger_Handler(db, tenant, managerB).Handle(new GetInventoryLedger_Query(), default);
        Assert.Equal(LegacyReportScope.OutsideYourShops, ledgerDenied.Code);
        db.ChangeTracker.Clear();
        var ledger = await new GetInventoryLedger_Handler(db, tenant, owner).Handle(new GetInventoryLedger_Query(), default);
        Assert.True(ledger.IsSuccess, ledger.Error);
        Assert.Single(ledger.Data!);

        // Manager B has a cost grant, but the valuation is the whole business: still refused.
        db.ChangeTracker.Clear();
        var valDenied = await new GetInventoryValuation_Handler(db, tenant, managerB).Handle(new GetInventoryValuation_Query(), default);
        Assert.Equal(LegacyReportScope.OutsideYourShops, valDenied.Code);
        db.ChangeTracker.Clear();
        var val = await new GetInventoryValuation_Handler(db, tenant, owner).Handle(new GetInventoryValuation_Query(), default);
        Assert.True(val.IsSuccess, val.Error);
        Assert.Equal(200m, val.Data!.TotalInventoryValue);

        db.ChangeTracker.Clear();
        var auditDenied = await new GetAuditLogs_Handler(db, tenant, managerB).Handle(new GetAuditLogs_Query(), default);
        Assert.Equal(LegacyReportScope.OutsideYourShops, auditDenied.Code);
        db.ChangeTracker.Clear();
        var audit = await new GetAuditLogs_Handler(db, tenant, owner).Handle(new GetAuditLogs_Query(), default);
        Assert.True(audit.IsSuccess, audit.Error);
        Assert.Equal(1, audit.Data!.TotalCount);

        // A bill looked up by its operation key: only from a shop the user may see.
        db.ChangeTracker.Clear();
        var otherShop = await new GetSaleByOperationKey_Handler(db, tenant, cashierB).Handle(new GetSaleByOperationKey_Query { OperationKey = keyA }, default);
        Assert.Equal(LegacyReportScope.OutsideYourShops, otherShop.Code);
        db.ChangeTracker.Clear();
        var ownShop = await new GetSaleByOperationKey_Handler(db, tenant, cashierB).Handle(new GetSaleByOperationKey_Query { OperationKey = keyB }, default);
        Assert.True(ownShop.IsSuccess, ownShop.Error);
        Assert.NotNull(ownShop.Data);
        _ = saleA;
    }

    [PostgreSqlC1Fact]
    public async Task A_business_without_shops_keeps_the_single_store_behaviour()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w51-0a-ss-" + tid.ToString("N")[..8]);
        var manager = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var now = DateTime.UtcNow;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            seed.Users.Add(new User { Id = manager.UserId, TenantId = tid, Email = $"{manager.UserId:N}@demo.test", PasswordHash = "x", FullName = "Demo Manager", Role = UserRole.StoreManager, IsActive = true });
            seed.AuditLogs.Add(new AuditLog { TenantId = tid, UserId = manager.UserId, UserRole = "StoreManager", Action = AuditAction.InvoiceGenerated, EntityType = "Sale", Description = "Synthetic", OccurredAt = now });
            await seed.SaveChangesAsync();
        }
        await using var db = new BoutiqueDbContext(options, tenant);
        var audit = await new GetAuditLogs_Handler(db, tenant, manager).Handle(new GetAuditLogs_Query(), default);
        Assert.True(audit.IsSuccess, audit.Error);
        Assert.Equal(1, audit.Data!.TotalCount);
        db.ChangeTracker.Clear();
        var dash = await new GetDashboardSummary_Handler(db, tenant, manager).Handle(new GetDashboardSummary_Query(), default);
        Assert.True(dash.IsSuccess, dash.Error);
        Assert.False(dash.Data!.LimitedToYourShops);
    }
}
