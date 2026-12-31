// W6-0b (GAP-W5-001 verification, W5.1 review Decision E): a manager limited to shop A asks the server - through the
// hosted API (JWT, TenantResolverMiddleware, policies, controllers, PostgreSQL) - for the data of shop B: report pages,
// direct API reads, drill-downs (bill, invoice, print history, return, shift, operation) and exports. Shop B's records
// carry unique marker values (invoice number SYNB-..., amounts 2222.22 / 4321.09 / 7777.77 / 6543.21). A request may be
// refused (4xx) or answered, but an answer must not contain any of shop B's markers. The owner sees them (the markers
// work). Each probe's status and verdict is written to the test output as evidence. All data is SYNTHETIC.

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Estimates;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Operations;
using BoutiquePOS.Domain.Entities.Printing;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace BoutiquePOS.Tests;

public class W6_0b_ShopScope_HttpTests : IClassFixture<SecurityApiFactory>
{
    private readonly SecurityApiFactory _factory;
    private readonly ITestOutputHelper _out;
    public W6_0b_ShopScope_HttpTests(SecurityApiFactory factory, ITestOutputHelper output) { _factory = factory; _out = output; }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        var t = new TenantContext();
        t.SetTenant(tenantId, "w6b");
        return new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, t);
    }

    private sealed record World(Guid TenantId, Guid OwnerId, Guid ManagerAId, Guid ShopA, Guid ShopB, Guid CustomerId,
        Guid SaleA, Guid SaleB, Guid ReturnB, Guid ShiftB, string InvoiceB, string KeyB, string[] MarkersB);

    private static async Task<World> Seed()
    {
        var tid = Guid.NewGuid();
        var sfx = tid.ToString("N")[..8].ToUpperInvariant();
        var now = DateTime.UtcNow;
        var today = TestBusinessDay.Of(now);   // GAP-W7-005: the business day the product stamps, not the IST calendar date
        var istToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time")));   // invoices carry the IST calendar date (SalePostingService)
        await using var db = NewDb(tid);
        db.Tenants.Add(new Tenant { Id = tid, Name = "W6-0b " + sfx, Slug = "w6b-" + sfx.ToLowerInvariant(), IsActive = true });
        User U(UserRole role, string name) => new()
        {
            TenantId = tid, Email = $"{name}-{Guid.NewGuid():N}@w6b.example", PasswordHash = "x", FullName = name, Role = role, IsActive = true,
        };
        var owner = U(UserRole.BoutiqueOwner, "owner");
        var managerA = U(UserRole.StoreManager, "manager-a");
        db.Users.AddRange(owner, managerA);

        // Shop B is in a second legal entity, so the open-dues probe (dues are per entity, W4) means something too.
        var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Entity " + sfx };
        var entityB = new LegalEntity { TenantId = tid, Name = "Synthetic Entity B " + sfx };
        var a = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "A1", Name = "Synthetic shop A" };   // main shop
        var b = new Shop { TenantId = tid, LegalEntityId = entityB.Id, Code = "B1", Name = "Synthetic shop B" };
        db.LegalEntities.AddRange(entity, entityB);
        db.Shops.AddRange(a, b);
        foreach (var cap in new[] { ShopCapability.View, ShopCapability.Sell, ShopCapability.Refund, ShopCapability.ManageStock, ShopCapability.ViewCost, ShopCapability.Export })
            db.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = managerA.Id, ShopId = a.Id, Capability = cap, GrantedByUserId = owner.Id });

        var customer = new Customer { TenantId = tid, Name = "Synthetic Customer " + sfx, MobileNumber = "9" + Random.Shared.Next(100000000, 999999999) };
        db.Customers.Add(customer);
        var category = new Category { TenantId = tid, Name = "Synthetic category " + sfx };
        db.Categories.Add(category);
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic item", GstRate = 18m, IsActive = true, ProductCode = "SYN-W6B-" + sfx };
        db.Products.Add(product);
        db.ProductVariants.Add(new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SYN-W6B-" + sfx, SellingPrice = 118m, CostPrice = 50m, IsActive = true });

        var invoiceIds = new Dictionary<Guid, Guid>();
        Sale Bill(Guid shop, decimal total, string number)
        {
            var sale = new Sale { TenantId = tid, CashierUserId = owner.Id, CustomerId = customer.Id, ShopId = shop, SubTotal = total, TaxableTotal = total / 1.18m, GstTotal = total - total / 1.18m, GrandTotal = total, CreatedAt = now };
            db.Sales.Add(sale);
            var invoice = new Invoice { TenantId = tid, SaleId = sale.Id, InvoiceNumber = number, InvoiceDate = istToday, GrandTotal = total, CustomerNameSnapshot = customer.Name };
            db.Invoices.Add(invoice);
            invoiceIds[sale.Id] = invoice.Id;
            return sale;
        }
        var invoiceB = "SYNB-" + sfx;
        var saleA = Bill(a.Id, 1111.11m, "SYNA-" + sfx);
        var saleB = Bill(b.Id, 2222.22m, invoiceB);
        var invoiceIdB = invoiceIds[saleB.Id];
        var returnB = new SaleReturn { TenantId = tid, OriginalSaleId = saleB.Id, ReturnReason = "Synthetic B", Status = ReturnStatus.Approved, TotalRefundableAmount = 4321.09m, ProcessedByUserId = owner.Id, ShopId = b.Id, ReturnDate = now };
        db.SaleReturns.Add(returnB);
        var shiftB = new Shift
        {
            TenantId = tid, StoreId = tid, ShopId = b.Id, CashierUserId = owner.Id, OpenedByUserId = owner.Id,
            OpenedAt = now, BusinessDate = today, OpeningFloat = 7777.77m, Status = ShiftStatus.Open,
        };
        db.Shifts.Add(shiftB);
        db.CustomerCollections.Add(new CustomerCollection
        {
            TenantId = tid, CustomerId = customer.Id, ShopId = b.Id, LegalEntityId = entityB.Id, Amount = 6543.21m, AppliedAmount = 0m,
            UnappliedAmount = 6543.21m, CollectedAt = now, CollectedByUserId = owner.Id, IdempotencyKey = Guid.NewGuid(), ReferenceNumber = "SYNB-COL-" + sfx,
        });
        db.CustomerLedgers.Add(new CustomerLedger
        {
            TenantId = tid, CustomerId = customer.Id, AmountDelta = 2222.22m, BalanceAfter = 2222.22m, State = CustomerLedgerState.Posted,
            ReferenceType = "Sale", ReferenceId = saleB.Id, ShopId = b.Id, LegalEntityId = entityB.Id, PostedAt = now, CreatedByUserId = owner.Id,
        });
        // W6-C02 (W6 review): marker records for the seven probes that were NOT_VERIFIED by marker, so the owner's answer
        // proves the data is there before the manager's answer is checked for its absence.
        var productB = new Product { TenantId = tid, CategoryId = category.Id, Name = "SYNB-ITEM-" + sfx, GstRate = 18m, IsActive = true, ProductCode = "SYNB-P-" + sfx };
        db.Products.Add(productB);
        var variantB = new ProductVariant { TenantId = tid, ProductId = productB.Id, Sku = "SYNB-V-" + sfx, SellingPrice = 2222.22m, CostPrice = 100m, IsActive = true };
        db.ProductVariants.Add(variantB);
        db.SaleItems.Add(new SaleItem
        {
            TenantId = tid, SaleId = saleB.Id, ProductVariantId = variantB.Id, Quantity = 1m, UnitPrice = 2222.22m, GstRate = 18m, TaxInclusiveSnapshot = true,
            TaxableAmount = 1883.24m, GstAmount = 338.98m, LineTotal = 2222.22m, ProductNameSnapshot = productB.Name, SkuSnapshot = variantB.Sku,
        });
        db.StockCounts.Add(new StockCount
        {
            TenantId = tid, CountNumber = "SYNB-CNT-" + sfx, LocationKind = StockLocationKind.Shop, LocationId = b.Id, ShopId = b.Id,
            Status = StockCountStatus.Submitted, CountedByUserId = owner.Id, SubmittedAt = now,
        });
        db.OperationAttempts.Add(new OperationAttempt
        {
            TenantId = tid, OperationKey = "SYNB-OP-" + sfx, OperationType = BoutiquePOS.Application.Common.Operations.OperationJournal.Sale,
            Status = OperationAttemptStatus.Failed, UserId = owner.Id, ShopId = b.Id, StartedAt = now, LastAttemptAt = now, AttemptCount = 1,
        });
        db.Estimates.Add(new Estimate
        {
            TenantId = tid, EstimateNumber = "SYNB-EST-" + sfx, ShopId = b.Id, CreatedByUserId = owner.Id, CustomerName = customer.Name,
            SubTotal = 2222.22m, TaxableTotal = 1883.24m, GstTotal = 338.98m, GrandTotal = 2222.22m,
        });
        db.DeliveryTasks.Add(new DeliveryTask
        {
            TenantId = tid, TaskNumber = "SYNB-DLV-" + sfx, SaleId = saleB.Id, InvoiceNumber = invoiceB, IssuingShopId = b.Id, IssuingLegalEntityId = entityB.Id,
            SupplyingShopId = b.Id, SupplyingKind = StockLocationKind.Shop, SupplyingLocationId = b.Id, CreatedByUserId = owner.Id,
        });
        db.InvoicePrintLogs.Add(new InvoicePrintLog
        {
            TenantId = tid, InvoiceId = invoiceIdB, PrintedByUserId = owner.Id, PrintedAt = now, PrintType = "Original", Reason = "SYNB-PRINT-" + sfx, ShopId = b.Id,
        });

        var keyB = "w6b-key-b-" + sfx;
        db.PostedOperations.Add(new PostedOperation { TenantId = tid, OperationKey = keyB, OperationType = "Sale", RequestFingerprint = "x", ResponseJson = JsonSerializer.Serialize(new { SaleId = saleB.Id, InvoiceNumber = invoiceB }) });
        await db.SaveChangesAsync();

        return new World(tid, owner.Id, managerA.Id, a.Id, b.Id, customer.Id, saleA.Id, saleB.Id, returnB.Id, shiftB.Id, invoiceB, keyB,
            new[] { invoiceB, "2222.22", "4321.09", "7777.77", "6543.21", "SYNB-COL-" + sfx,
                    "SYNB-ITEM-" + sfx, "SYNB-CNT-" + sfx, "SYNB-OP-" + sfx, "3333.33", "SYNB-EST-" + sfx, "SYNB-DLV-" + sfx, "SYNB-PRINT-" + sfx });
    }

    private HttpClient Client(Guid userId, string role, Guid tenantId)
    {
        string token;
        using (var scope = _factory.Services.CreateScope())
            token = scope.ServiceProvider.GetRequiredService<IJwtService>().GenerateToken(userId, $"{userId:N}@w6b.example", role, tenantId);
        var c = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    private static IEnumerable<(string Label, string Url)> Probes(World w)
    {
        var d = TestBusinessDay.Today().ToString("yyyy-MM-dd");   // GAP-W7-005: business day, not the UTC date
        var from = DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd");
        var to = DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-dd");
        // Report pages and exports
        yield return ("dashboard summary", "/api/dashboard/summary");
        yield return ("business summary (group)", $"/api/business-reports/summary?scope=Group&from={from}&to={to}");
        yield return ("business summary (shop B)", $"/api/business-reports/summary?scope=Shop&shopId={w.ShopB}&from={from}&to={to}");
        yield return ("business documents (shop B)", $"/api/business-reports/documents?scope=Shop&shopId={w.ShopB}&from={from}&to={to}");
        yield return ("business documents (group)", $"/api/business-reports/documents?scope=Group&from={from}&to={to}");
        yield return ("business items (group)", $"/api/business-reports/items?scope=Group&dimension=product&from={from}&to={to}");
        yield return ("legacy sales report", $"/api/reports/sales?fromDate={from}&toDate={to}");
        yield return ("legacy customers report", $"/api/reports/customers?fromDate={from}&toDate={to}");
        yield return ("legacy tax / HSN report", $"/api/reports/tax-hsn?fromDate={from}&toDate={to}");
        yield return ("legacy margin report", $"/api/reports/margin?fromDate={from}&toDate={to}");
        yield return ("customer balances CSV export", "/api/reports/customer-balances?format=csv");
        yield return ("daily reconciliation", $"/api/reconciliation/daily?businessDate={d}&storeId={w.TenantId}");
        yield return ("day book shop B", $"/api/daybook?shopId={w.ShopB}&date={d}");
        yield return ("tenders shop B", $"/api/tenders?shopId={w.ShopB}&date={d}");
        yield return ("expenses shop B", $"/api/expenses?shopId={w.ShopB}&date={d}");
        yield return ("exception list", "/api/exceptions");
        yield return ("operation status list", "/api/operations");
        yield return ("audit log", "/api/audit-log");
        yield return ("stock ledger", "/api/inventory/ledger");
        // Lists that can hold another shop's records
        yield return ("return history", "/api/returns");
        yield return ("shift list", "/api/shifts");
        yield return ("customer purchase history", $"/api/customers/{w.CustomerId}/purchase-history");
        yield return ("customer spending summary", $"/api/customers/{w.CustomerId}/spending-summary");
        yield return ("customer collections", $"/api/collections/{w.CustomerId}");
        yield return ("customer open dues", $"/api/collections/{w.CustomerId}/open-dues");
        yield return ("estimates", "/api/estimates");
        yield return ("deliveries", "/api/deliveries");
        // Drill-downs into shop B's records
        yield return ("bill of shop B", $"/api/sales/{w.SaleB}");
        yield return ("GST invoice of shop B", $"/api/gst-invoice/{w.SaleB}");
        yield return ("print history of shop B", $"/api/print/history/{w.SaleB}");
        yield return ("return of shop B", $"/api/returns/{w.ReturnB}");
        yield return ("returnable items of shop B bill", $"/api/returns/invoice/{w.SaleB}/items");
        yield return ("returnable items by B invoice number", $"/api/returns/by-invoice-number/items?invoiceNumber={w.InvoiceB}");
        yield return ("shift of shop B", $"/api/shifts/{w.ShiftB}");
        yield return ("bill by B operation key", $"/api/sales/by-idempotency-key/{w.KeyB}");
    }

    [PostgreSqlC1Fact]
    public async Task A_shop_limited_manager_gets_nothing_of_another_shop_from_the_server()
    {
        var w = await Seed();
        var manager = Client(w.ManagerAId, "StoreManager", w.TenantId);
        var owner = Client(w.OwnerId, "BoutiqueOwner", w.TenantId);
        var leaks = new List<string>();
        var ownerBlind = new List<string>();
        _out.WriteLine("Probe | owner status, shop B data seen | manager A status | shop B data in manager's answer");
        foreach (var (label, url) in Probes(w))
        {
            var ownerRes = await owner.GetAsync(url);
            var ownerBody = await ownerRes.Content.ReadAsStringAsync();
            var ownerSees = w.MarkersB.Count(m => ownerBody.Contains(m, StringComparison.OrdinalIgnoreCase)) > 0;
            var res = await manager.GetAsync(url);
            var body = await res.Content.ReadAsStringAsync();
            var found = w.MarkersB.Where(m => body.Contains(m, StringComparison.OrdinalIgnoreCase)).ToList();
            var leaked = res.IsSuccessStatusCode && found.Count > 0;
            _out.WriteLine($"{label} | {(int)ownerRes.StatusCode}, {(ownerSees ? "yes" : "no")} | {(int)res.StatusCode} | {(leaked ? "LEAK: " + string.Join(", ", found) : "none")}");
            if (leaked) leaks.Add($"{label} ({url}) returned {(int)res.StatusCode} with {string.Join(", ", found)}");
            if (OwnerMustSeeMarker.Contains(label) && !ownerSees) ownerBlind.Add($"{label} ({url}) owner {(int)ownerRes.StatusCode}");
            Assert.NotEqual(HttpStatusCode.InternalServerError, res.StatusCode);
        }
        Assert.True(leaks.Count == 0, "Shop B data reached the shop A manager:\n" + string.Join("\n", leaks));
        // W6-C02: for these probes the marker must be visible to the owner, or the manager's empty answer proves nothing.
        Assert.True(ownerBlind.Count == 0, "The owner did not see shop B's marker, so the probe is not verified:\n" + string.Join("\n", ownerBlind));
    }

    // The 21 probes PASS at W6-0b plus the 7 that were NOT_VERIFIED by marker (W6-C02). The other 7 are refused (403) to the
    // manager and carry no shop B data for the owner either (PASS by refusal).
    private static readonly HashSet<string> OwnerMustSeeMarker = new()
    {
        "dashboard summary", "business summary (group)", "business summary (shop B)", "business documents (shop B)", "business documents (group)",
        "legacy sales report", "customer balances CSV export", "daily reconciliation", "day book shop B", "return history", "shift list",
        "customer purchase history", "customer collections", "customer open dues", "bill of shop B", "GST invoice of shop B",
        "return of shop B", "returnable items of shop B bill", "returnable items by B invoice number", "shift of shop B", "bill by B operation key",
        // W6-C02
        "business items (group)", "exception list", "operation status list", "customer spending summary", "estimates", "deliveries", "print history of shop B",
    };

    [PostgreSqlC1Fact]
    public async Task The_older_whole_business_reports_stay_owner_only_and_the_markers_are_visible_to_the_owner()
    {
        var w = await Seed();
        var manager = Client(w.ManagerAId, "StoreManager", w.TenantId);
        var from = DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd");
        var to = DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-dd");
        foreach (var url in new[]
                 {
                     $"/api/reports/sales?fromDate={from}&toDate={to}", $"/api/reports/stock-movement?fromDate={from}&toDate={to}",
                     $"/api/reports/products?fromDate={from}&toDate={to}", $"/api/reports/customers?fromDate={from}&toDate={to}",
                     $"/api/reports/tax-hsn?fromDate={from}&toDate={to}", "/api/reports/customer-balances",
                     "/api/reports/supplier-payables", "/api/reports/inventory-valuation", $"/api/reports/margin?fromDate={from}&toDate={to}",
                 })
            Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(url)).StatusCode);

        // The owner sees shop B's bill and shift: the markers would show a leak.
        var owner = Client(w.OwnerId, "BoutiqueOwner", w.TenantId);
        var bill = await owner.GetAsync($"/api/sales/{w.SaleB}");
        Assert.Equal(HttpStatusCode.OK, bill.StatusCode);
        Assert.Contains("2222.22", await bill.Content.ReadAsStringAsync());
        var shift = await owner.GetAsync($"/api/shifts/{w.ShiftB}");
        Assert.Equal(HttpStatusCode.OK, shift.StatusCode);
        Assert.Contains("7777.77", await shift.Content.ReadAsStringAsync());
    }

    [PostgreSqlC1Fact]
    public async Task A_shop_limited_manager_cannot_close_or_add_cash_to_another_shops_shift()
    {
        var w = await Seed();
        var manager = Client(w.ManagerAId, "StoreManager", w.TenantId);
        static StringContent Json(string body) => new(body, System.Text.Encoding.UTF8, "application/json");

        var close = await manager.PostAsync($"/api/shifts/{w.ShiftB}/close", Json("{\"countedCash\":0,\"varianceReason\":\"Synthetic W6-0b\"}"));
        Assert.Equal(HttpStatusCode.Forbidden, close.StatusCode);
        Assert.Contains(LegacyScopeCode, await close.Content.ReadAsStringAsync());

        var cash = await manager.PostAsync($"/api/shifts/{w.ShiftB}/cash-movements",
            Json("{\"type\":\"PaidOut\",\"reason\":\"PettyExpense\",\"amount\":10,\"reasonDetail\":\"Synthetic W6-0b\"}"));
        Assert.Equal(HttpStatusCode.Forbidden, cash.StatusCode);
        Assert.Contains(LegacyScopeCode, await cash.Content.ReadAsStringAsync());

        var detail = await manager.GetAsync($"/api/shifts/{w.ShiftB}");
        Assert.Equal(HttpStatusCode.Forbidden, detail.StatusCode);

        await using var db = NewDb(w.TenantId);
        var shift = await db.Shifts.IgnoreQueryFilters().AsNoTracking().SingleAsync(s => s.Id == w.ShiftB);
        Assert.Equal(ShiftStatus.Open, shift.Status);
        Assert.False(await db.CashMovements.IgnoreQueryFilters().AnyAsync(m => m.ShiftId == w.ShiftB));
    }

    private const string LegacyScopeCode = "outside_your_shops";
}
