// C4 Step 2 (Antigravity handoff, 08 Dec 2026) — six HTTP-level tests:
//   1. Daily Reconciliation: role access + tenant/store isolation
//   2. Damaged Stock: approval-token authorization + disposal roundtrip
//   3. Customer Balances CSV: BOM, headers, formula neutralization, tenant isolation
//   4. Reports: Owner/Cashier/StoreManager role policy across all nine report
//      endpoints, plus tenant-isolated JSON-data assertions for the eight
//      endpoints with their own data model (Customer Balances' data/CSV
//      assertions live in Test 3)
//   5. UPI refund confirmation: role policy, workflow, failed-request-unchanged proof
//   6. Exchange HTTP idempotency: 201, replay header, 409 conflict, exactly-one-persisted
//
// Execution status — two distinct things, not to be conflated:
//   - The underlying WORKFLOWS for Daily Reconciliation (Test 1) and Exchange
//     (Test 6) were validated previously, in earlier work on this branch
//     (outside this file) — see C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests.cs
//     and the prior ProcessExchange_SettlementTests/A03/A04 evidence referenced
//     in the C4 docs. That prior validation is what "already validated" refers
//     to below for Tests 1 and 6.
//   - The six TEST METHODS AS WRITTEN IN THIS FILE have NOT been executed in
//     this engagement — this sandbox has no dotnet, so nothing in this file has
//     been compiled or run here. "Already validated" for Tests 1/6 means the
//     workflow and its assertions were traced against source and match prior
//     validated behavior, not that these specific method bodies have a green
//     run. Tests 2, 3, and 4 are new in this file and have no execution history
//     at all, validated or otherwise.
//   - Test 5 (UPI) is included unchanged, untouched by any of the three review
//     rounds, and carries no established pass or fail result from me or from
//     anything visible in this engagement — it is neither "validated" nor
//     "confirmed failing"; its status is simply unknown pending an actual run.
//
// This file has not been written to disk, staged, committed, or run — proposed
// diff only, pending explicit approval.
//
// Built on the existing SecurityApiFactory harness from
// C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests.cs (that file is NOT modified
// — this is a new, additive class reusing its public WebApplicationFactory). Seeding
// and auth helpers are duplicated locally rather than exposing that file's private
// members, to avoid touching it at all.
//
// Revision history (this diff has gone through three review rounds):
//   - Round 1: initial six-test proposal.
//   - Round 2: Test 4 expanded from Sales-only to all nine ReportsController
//     endpoints (role policy: ReportsController is [Authorize(RequireOwner)] at
//     class level — confirmed by direct source read, line 25 — every action
//     requires BoutiqueOwner/SuperAdmin; Cashier AND StoreManager both get 403),
//     plus tenant-isolated real-data assertions. Test 3's formula-sanitization
//     assertion was corrected (CsvSanitizer prefixes a SINGLE un-doubled quote
//     for formula triggers; RFC-4180 quoting doubles only embedded " chars, not
//     apostrophes) and a UnagedBalance assertion was added. Test 2 gained an
//     ApprovalToken.ReferenceEntityId assertion.
//   - Round 3: removed the Tax/HSN and Supplier Payables CSV assertions added
//     in Round 2. No repo document — checked
//     docs/c4/C4_ADR_006_Reports_Reconciliation_Exports.md, the only ADR
//     governing report/export acceptance — requires CSV-path coverage for
//     those two beyond Customer Balances (which Test 3 already covers, and
//     which ADR 006's own "Known gaps" table singles out by name). Test 4 now
//     covers JSON only for the eight non-Customer-Balances report endpoints.
//   - Round 4 (this version): documentation-only correction to this header —
//     distinguishes prior workflow validation (Tests 1/6) from this file's own
//     execution status (none of the six methods have been run here), and
//     clarifies Test 5 has no established pass/fail result. No test logic,
//     assertions, fixtures, or scope changed.
//
// Corrected-findings notes (Step 2 review, 07-08 Dec 2026), unchanged throughout:
//   - OpenShift_Handler.cs pins exactly one StoreId per tenant (ShopConfiguration
//     P0-6) — there is no multi-store-per-tenant case in this codebase. "Store
//     scoping" below is therefore proven as two tenants, each with its own single
//     store, not two stores under one tenant.
//   - Test 1 also directly exercises the disclosed finding that SalesGross/SalesNet/
//     etc. in DailyReconciliationService are filtered by TenantId only, never by the
//     supplied storeId query parameter — passing another tenant's storeId must not
//     change what is returned.
//   - ProcessExchange_Handler (ShiftGuard's isCash gate) requires an open shift only
//     when a cash tender or cash leftover refund is used. Test 6 deliberately uses an
//     R == G (equal-value) exchange so no payment and therefore no shift is needed —
//     this keeps the fixture minimal without touching financial rules.
//   - The StoreId first-shift concurrency race disclosed in that review (no row lock
//     in OpenShift_Handler, confirmed via ShopConfigurationConfiguration.cs) is NOT
//     covered here — out of scope per instruction, disclosed in the report only.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BoutiquePOS.Application.Features.DamagedStock;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Reports.Customers;
using BoutiquePOS.Application.Features.Reports.Inventory;
using BoutiquePOS.Application.Features.Reports.InventoryValuation;
using BoutiquePOS.Application.Features.Reports.Margin;
using BoutiquePOS.Application.Features.Reports.Products;
using BoutiquePOS.Application.Features.Reports.Sales;
using BoutiquePOS.Application.Features.Reports.SupplierPayables;
using BoutiquePOS.Application.Features.Reports.Tax;
using BoutiquePOS.Application.Features.Returns.ConfirmUpiRefund;
using BoutiquePOS.Application.Features.Returns.ProcessExchange;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class C4_Step2_HttpWorkflow_Tests : IClassFixture<SecurityApiFactory>
{
    private readonly SecurityApiFactory _factory;

    // Server-side enums are serialized as JSON strings (Program.cs registers a
    // global JsonStringEnumConverter on the MVC JSON options). The default options
    // System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<T>() uses when
    // called with no options argument do NOT include that converter, so any DTO with
    // an enum-typed property fails to deserialize without this. Pass JsonOpts
    // explicitly to every ReadFromJsonAsync<T>() call in this file.
    private static readonly JsonSerializerOptions JsonOpts =
        new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public C4_Step2_HttpWorkflow_Tests(SecurityApiFactory factory) => _factory = factory;

    // -- shared seeding/auth helpers (unchanged across all rounds) -----------

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        var t = new TenantContext();
        t.SetTenant(tenantId, "step2");
        return new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, t);
    }

    private sealed record Shop(Guid TenantId, Guid CashierId, string CashierEmail,
        Guid ManagerId, Guid OwnerId, string ManagerEmail, string ManagerPin);

    private static async Task<Shop> SeedShop()
    {
        var tenantId = Guid.NewGuid();
        var slug = "step2-" + tenantId.ToString("N")[..10];
        await using var db = NewDb(tenantId);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "Step2 " + slug, Slug = slug, IsActive = true });
        var hasher = new PasswordHasher();
        User U(UserRole role, string prefix, string? pin = null) => new()
        {
            TenantId = tenantId, Email = $"{prefix}-{Guid.NewGuid():N}@step2.example", PasswordHash = "x",
            FullName = $"{prefix} {slug}", Role = role, IsActive = true,
            PinHash = pin is null ? null : hasher.Hash(pin), PinSetAt = pin is null ? null : DateTime.UtcNow,
        };
        var cashier = U(UserRole.Cashier, "cashier");
        var manager = U(UserRole.StoreManager, "manager", "4321");
        var owner   = U(UserRole.BoutiqueOwner, "owner");
        db.Users.AddRange(cashier, manager, owner);
        await db.SaveChangesAsync();
        return new Shop(tenantId, cashier.Id, cashier.Email, manager.Id, owner.Id, manager.Email, "4321");
    }

    private string Token(Guid userId, string role, Guid tenantId)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtService>()
            .GenerateToken(userId, $"{userId:N}@step2.example", role, tenantId);
    }

    private HttpClient Client(string? bearer = null)
    {
        var c = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (bearer is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return c;
    }

    private static async Task<(Guid VariantId, Guid ProductId)> SeedVariantWithStock(
        BoutiqueDbContext db, Guid tenantId, decimal sellingPrice, decimal gstRate,
        decimal qtyOnHand, decimal averageCost = 60m)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var category = new Category { TenantId = tenantId, Name = "Step2Cat-" + suffix };
        var product = new Product
        {
            TenantId = tenantId, Name = "Step2Prod-" + suffix, ProductCode = "S2-" + suffix,
            CategoryId = category.Id, GstRate = gstRate, IsTaxInclusive = false, IsActive = true,
        };
        var variant = new ProductVariant
        {
            TenantId = tenantId, ProductId = product.Id, Sku = "S2-SKU-" + suffix,
            SellingPrice = sellingPrice, IsActive = true,
        };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tenantId, ProductVariantId = variant.Id, QuantityOnHand = qtyOnHand,
            AverageCost = averageCost, TotalCostValue = qtyOnHand * averageCost, LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return (variant.Id, product.Id);
    }

    // ================================================================
    // Test 1 — Daily Reconciliation: role access + tenant/store isolation
    // Workflow previously validated; this method itself is unrun — see header.
    // ================================================================
    [PostgreSqlC1Fact]
    public async Task DailyReconciliation_IsTenantScoped_RegardlessOfSuppliedStoreId()
    {
        var a = await SeedShop();
        var b = await SeedShop();
        var businessDate = BusinessDayResolver.GetBusinessDate(DateTime.UtcNow, new ShopConfiguration());

        async Task SeedShiftAndSale(Shop shop, decimal grandTotal)
        {
            await using var db = NewDb(shop.TenantId);
            var shift = new Shift
            {
                TenantId = shop.TenantId, StoreId = shop.TenantId, CashierUserId = shop.CashierId,
                OpenedByUserId = shop.CashierId, OpenedAt = DateTime.UtcNow, BusinessDate = businessDate,
                OpeningFloat = 0m, Status = ShiftStatus.Open,
            };
            db.Shifts.Add(shift);
            var sale = new Sale
            {
                TenantId = shop.TenantId, CashierUserId = shop.CashierId, ShiftId = shift.Id,
                SubTotal = grandTotal, ItemDiscountTotal = 0m, InvoiceDiscountAmount = 0m,
                TaxableTotal = grandTotal, GstTotal = 0m, GrandTotal = grandTotal,
            };
            db.Sales.Add(sale);
            await db.SaveChangesAsync();
        }

        await SeedShiftAndSale(a, 300m);
        await SeedShiftAndSale(b, 777m);

        var route = (Guid storeId) =>
            $"/api/reconciliation/daily?businessDate={businessDate:yyyy-MM-dd}&storeId={storeId}";

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client().GetAsync(route(a.TenantId))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Client(Token(a.CashierId, "Cashier", a.TenantId)).GetAsync(route(a.TenantId))).StatusCode);

        var aOwner = Client(Token(a.OwnerId, "BoutiqueOwner", a.TenantId));
        var ownReport = await (await aOwner.GetAsync(route(a.TenantId)))
            .Content.ReadFromJsonAsync<DailyReconciliationReport>(JsonOpts);
        Assert.Equal(300m, ownReport!.SalesGross);

        var wrongStoreReport = await (await aOwner.GetAsync(route(b.TenantId)))
            .Content.ReadFromJsonAsync<DailyReconciliationReport>(JsonOpts);
        Assert.Equal(300m, wrongStoreReport!.SalesGross);
        Assert.NotEqual(777m, wrongStoreReport.SalesGross);

        var bReport = await (await Client(Token(b.OwnerId, "BoutiqueOwner", b.TenantId)).GetAsync(route(b.TenantId)))
            .Content.ReadFromJsonAsync<DailyReconciliationReport>(JsonOpts);
        Assert.Equal(777m, bReport!.SalesGross);
    }

    // ================================================================
    // Test 2 — Damaged Stock: approval-token authorization + disposal roundtrip
    // Contains the agreed ReferenceEntityId addition.
    // ================================================================
    [PostgreSqlC1Fact]
    public async Task DamagedStock_ApprovalTokenAndDisposal_FullHttpRoundTrip()
    {
        var shopA = await SeedShop();
        var shopB = await SeedShop();

        await using var db = NewDb(shopA.TenantId);
        var (variantId, _) = await SeedVariantWithStock(db, shopA.TenantId, 250m, 0m, qtyOnHand: 10m);

        var cashier = Client(Token(shopA.CashierId, "Cashier", shopA.TenantId));

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Client().PostAsJsonAsync("/api/damaged-stock/dispose", new { })).StatusCode);

        var nonManager = await cashier.PostAsJsonAsync("/api/damaged-stock/approval-token", new
        {
            productVariantId = variantId, quantity = 2m, from = "Sellable", to = "WrittenOff",
            reason = "test disposal", managerEmail = shopA.CashierEmail, pin = "0000",
        });
        Assert.Equal(HttpStatusCode.BadRequest, nonManager.StatusCode);
        Assert.Contains("Only managers and owners can", await nonManager.Content.ReadAsStringAsync());

        var crossTenant = await cashier.PostAsJsonAsync("/api/damaged-stock/approval-token", new
        {
            productVariantId = variantId, quantity = 2m, from = "Sellable", to = "WrittenOff",
            reason = "test disposal", managerEmail = shopB.ManagerEmail, pin = shopB.ManagerPin,
        });
        Assert.Equal(HttpStatusCode.BadRequest, crossTenant.StatusCode);
        Assert.Contains("Manager not found", await crossTenant.Content.ReadAsStringAsync());

        var tokenResp = await cashier.PostAsJsonAsync("/api/damaged-stock/approval-token", new
        {
            productVariantId = variantId, quantity = 2m, from = "Sellable", to = "WrittenOff",
            reason = "test disposal", managerEmail = shopA.ManagerEmail, pin = shopA.ManagerPin,
        });
        Assert.Equal(HttpStatusCode.OK, tokenResp.StatusCode);
        var approval = await tokenResp.Content.ReadFromJsonAsync<RequestDamagedStockToken_Response>(JsonOpts);

        var disposeResp = await cashier.PostAsJsonAsync("/api/damaged-stock/dispose", new
        {
            productVariantId = variantId, quantity = 2m, from = "Sellable", to = "WrittenOff",
            approvalTokenId = approval!.ApprovalTokenId, reason = "test disposal",
        });
        Assert.Equal(HttpStatusCode.OK, disposeResp.StatusCode);
        var disposed = await disposeResp.Content.ReadFromJsonAsync<DisposeStock_Response>(JsonOpts);
        Assert.Equal(8m, disposed!.SellableAfter);
        Assert.Equal(2m, disposed.WrittenOffAfter);

        db.ChangeTracker.Clear();
        var stock = await db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == variantId);
        Assert.Equal(8m, stock.QuantityOnHand);
        Assert.Equal(2m, stock.WrittenOffQuantity);

        var token = await db.ApprovalTokens.IgnoreQueryFilters().SingleAsync(t => t.Id == approval.ApprovalTokenId);
        Assert.NotNull(token.ConsumedAt);
        Assert.Equal("InventoryStock", token.ReferenceEntityType);
        // Agreed addition: the token must be bound to the exact InventoryStock row
        // it disposed against, not merely tagged with the right entity-type string.
        Assert.Equal(stock.Id, token.ReferenceEntityId);

        Assert.Equal(1, await db.InventoryLedger.IgnoreQueryFilters()
            .CountAsync(l => l.ProductVariantId == variantId && l.MovementType == MovementType.WriteOff));
    }

    // ================================================================
    // Test 3 — Customer Balances CSV: BOM, headers, formula neutralization,
    // UnagedBalance, tenant isolation
    // Contains the agreed corrected sanitization/quoting assertion and the
    // agreed UnagedBalance assertion.
    // ================================================================
    [PostgreSqlC1Fact]
    public async Task CustomerBalancesCsv_BomHeadersFormulaNeutralization_AndTenantIsolation()
    {
        var a = await SeedShop();
        var b = await SeedShop();

        async Task SeedCustomerWithBalance(Shop shop, string name, decimal amount)
        {
            await using var db = NewDb(shop.TenantId);
            var customer = new Customer { TenantId = shop.TenantId, Name = name, MobileNumber = "9000000000", IsActive = true };
            db.Customers.Add(customer);
            db.CustomerLedgers.Add(new CustomerLedger
            {
                TenantId = shop.TenantId, CustomerId = customer.Id, State = CustomerLedgerState.Posted,
                AmountDelta = amount, BalanceAfter = amount, ReferenceType = "Sale",
                PostedAt = DateTime.UtcNow, CreatedByUserId = shop.CashierId,
            });
            await db.SaveChangesAsync();
        }

        // Exercises all three CsvSanitizer/CsvExporter code paths at once:
        //   - leading '=' is a formula trigger -> single '\'' prefix (NOT doubled)
        //   - the comma in "a,b" forces RFC-4180 quoting
        //   - the embedded " is a real CSV quote char -> doubled to "" inside the cell
        await SeedCustomerWithBalance(a, "=HYPERLINK(\"http://evil.example/a,b\")", 450.00m);
        await SeedCustomerWithBalance(b, "ShopB-OnlyCustomer", 999.00m);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Client().GetAsync("/api/reports/customer-balances?format=csv")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Client(Token(a.CashierId, "Cashier", a.TenantId))
                .GetAsync("/api/reports/customer-balances?format=csv")).StatusCode);

        var res = await Client(Token(a.OwnerId, "BoutiqueOwner", a.TenantId))
            .GetAsync("/api/reports/customer-balances?format=csv");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/csv", res.Content.Headers.ContentType?.MediaType);

        var bytes = await res.Content.ReadAsByteArrayAsync();
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var text = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        var firstLine = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].TrimEnd('\r');
        Assert.Equal(
            "CustomerId,Name,MobileNumber,PostedBalance,PendingAuthorized,ApprovedLimit,OverLimit,Age0To30,Age31To60,Age61To90,Age90Plus,UnagedBalance",
            firstLine);

        // CsvSanitizer.Sanitize: text[0]=='=' -> prefix with a single "'" (not doubled);
        // needsQuotes is true (comma + embedded " + leading "'"); the embedded "
        // characters are doubled, the prefixed "'" is NOT doubled (it isn't a ").
        Assert.Contains("\"'=HYPERLINK(\"\"http://evil.example/a,b\"\")\"", text);
        Assert.DoesNotContain("ShopB-OnlyCustomer", text);

        // UnagedBalance: GetCustomerBalancesReport_Handler computes
        // UnagedBalance = PostedBalance - aged; with no CustomerCollectionAllocations
        // recorded, the whole 450 charge is "open" and ages into Age0To30 (posted
        // just now), so UnagedBalance must be 0.00 and Age0To30 must be 450.00.
        Assert.Contains("450.00,0.00,,No,450.00,0.00,0.00,0.00,0.00", text);
    }

    // ================================================================
    // Test 4 — Reports: Owner/Cashier/StoreManager role policy across all nine
    // ReportsController endpoints, plus tenant-isolated JSON-data assertions for
    // the eight endpoints with separate data (Customer Balances' data/CSV
    // assertions live in Test 3). No CSV checks here per the agreed scope.
    // ================================================================
    private sealed record ReportFixture(
        string Sku, string ProductName, string Hsn, string SupplierCode,
        decimal SaleGross, decimal GstAmount, decimal UnitCost,
        decimal StockQty, decimal AverageCost, decimal LedgerStockIn,
        decimal SupplierPayable, Guid CustomerId, string CustomerName);

    private static async Task<ReportFixture> SeedReportsFixture(Shop shop, DateOnly invoiceDate,
        decimal saleGross, decimal gstAmount, decimal unitCost, decimal stockQty, decimal averageCost,
        decimal ledgerStockIn, decimal supplierPayable)
    {
        await using var db = NewDb(shop.TenantId);
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var category = new Category { TenantId = shop.TenantId, Name = "RptCat-" + suffix };
        var product = new Product
        {
            TenantId = shop.TenantId, Name = "RptProd-" + suffix, ProductCode = "RPT-" + suffix,
            CategoryId = category.Id, GstRate = 5m, IsTaxInclusive = false, IsActive = true,
        };
        var variant = new ProductVariant
        {
            TenantId = shop.TenantId, ProductId = product.Id, Sku = "RPT-SKU-" + suffix,
            SellingPrice = saleGross, IsActive = true,
        };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = shop.TenantId, ProductVariantId = variant.Id, QuantityOnHand = stockQty,
            AverageCost = averageCost, TotalCostValue = stockQty * averageCost, LastUpdatedAt = DateTime.UtcNow,
        });
        db.InventoryLedger.Add(new InventoryLedger
        {
            TenantId = shop.TenantId, ProductVariantId = variant.Id, MovementType = MovementType.StockEntry,
            ReferenceId = Guid.NewGuid(), QuantityBefore = 0m, QuantityChange = ledgerStockIn,
            QuantityAfter = ledgerStockIn, Reason = "RPT fixture stock-in", CreatedByUserId = shop.CashierId,
            OccurredAt = DateTime.UtcNow,
        });

        var customer = new Customer
        {
            TenantId = shop.TenantId, Name = "RptCust-" + suffix, MobileNumber = "9000000001", IsActive = true,
        };
        db.Customers.Add(customer);

        var hsn = "RPT-HSN-" + suffix;
        var sale = new Sale
        {
            TenantId = shop.TenantId, CashierUserId = shop.CashierId, CustomerId = customer.Id,
            SubTotal = saleGross, ItemDiscountTotal = 0m, InvoiceDiscountAmount = 0m,
            TaxableTotal = saleGross, GstTotal = gstAmount, GrandTotal = saleGross + gstAmount,
        };
        var saleItem = new SaleItem
        {
            TenantId = shop.TenantId, SaleId = sale.Id, ProductVariantId = variant.Id,
            Quantity = 1m, UnitPrice = saleGross, GstRate = 5m, TaxInclusiveSnapshot = false,
            TaxableAmount = saleGross, GstAmount = gstAmount, LineTotal = saleGross + gstAmount,
            UnitCostSnapshot = unitCost, HsnCodeSnapshot = hsn,
        };
        db.Sales.Add(sale);
        db.SaleItems.Add(saleItem);
        db.Invoices.Add(new Invoice
        {
            TenantId = shop.TenantId, SaleId = sale.Id,
            InvoiceNumber = "INV-RPT-" + suffix, InvoiceDate = invoiceDate, GrandTotal = saleGross + gstAmount,
        });

        var supplierCode = "SUP-" + suffix;
        var supplier = new Supplier
        {
            TenantId = shop.TenantId, SupplierCode = supplierCode, Name = "RptSupplier-" + suffix,
            IsActive = true, CreatedByUserId = shop.CashierId,
        };
        db.Suppliers.Add(supplier);
        db.SupplierLedgers.Add(new SupplierLedger
        {
            TenantId = shop.TenantId, SupplierId = supplier.Id, MovementType = SupplierLedgerMovementType.BillPosted,
            ReferenceId = Guid.NewGuid(), AmountDelta = supplierPayable, BalanceAfter = supplierPayable,
            Reason = "RPT fixture bill", CreatedByUserId = shop.CashierId, OccurredAt = DateTime.UtcNow,
        });

        await db.SaveChangesAsync();
        return new ReportFixture(variant.Sku, product.Name, hsn, supplierCode, saleGross, gstAmount, unitCost,
            stockQty, averageCost, ledgerStockIn, supplierPayable, customer.Id, customer.Name);
    }

    [PostgreSqlC1Fact]
    public async Task Reports_RequireOwner_AndAreTenantIsolated_AcrossAllNineEndpoints()
    {
        var a = await SeedShop();
        var b = await SeedShop();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        // 3-day window absorbs BusinessDayResolver's cutoff adjustment for the
        // two reports (tax-hsn, margin) that bucket by business date off
        // Sale.CreatedAt rather than off the Invoice.InvoiceDate I set directly.
        var wideFrom = today.AddDays(-1);
        var wideTo = today.AddDays(1);

        // Distinct figures per shop so a cross-tenant leak shows up as a wrong
        // total, not merely an extra row.
        var fa = await SeedReportsFixture(a, today, saleGross: 100m, gstAmount: 5m, unitCost: 60m,
            stockQty: 10m, averageCost: 60m, ledgerStockIn: 5m, supplierPayable: 500m);
        var fb = await SeedReportsFixture(b, today, saleGross: 300m, gstAmount: 15m, unitCost: 180m,
            stockQty: 20m, averageCost: 90m, ledgerStockIn: 8m, supplierPayable: 900m);

        // ── Role policy: every report action requires RequireOwner. Confirmed by
        // direct read of ReportsController.cs line 25 — the policy is declared
        // once at class level with no per-action override. ─────────────────────
        var roleCheckRoutes = new[]
        {
            $"/api/reports/sales?fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}&groupBy=Daily",
            "/api/reports/stock-movement",
            $"/api/reports/products?fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}&topN=10",
            $"/api/reports/customers?fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}&topN=10",
            $"/api/reports/tax-hsn?fromDate={wideFrom:yyyy-MM-dd}&toDate={wideTo:yyyy-MM-dd}",
            "/api/reports/customer-balances",
            "/api/reports/supplier-payables",
            "/api/reports/inventory-valuation",
            $"/api/reports/margin?fromDate={wideFrom:yyyy-MM-dd}&toDate={wideTo:yyyy-MM-dd}",
        };
        var anonClient = Client();
        var cashierClient = Client(Token(a.CashierId, "Cashier", a.TenantId));
        var managerClient = Client(Token(a.ManagerId, "StoreManager", a.TenantId));
        foreach (var route in roleCheckRoutes)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync(route)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await cashierClient.GetAsync(route)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await managerClient.GetAsync(route)).StatusCode);
        }

        var ownerA = Client(Token(a.OwnerId, "BoutiqueOwner", a.TenantId));
        var ownerB = Client(Token(b.OwnerId, "BoutiqueOwner", b.TenantId));

        // ── Sales ────────────────────────────────────────────────────────────
        var salesRoute = $"/api/reports/sales?fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}&groupBy=Daily";
        var salesA = await (await ownerA.GetAsync(salesRoute)).Content.ReadFromJsonAsync<SalesReportResponse>(JsonOpts);
        Assert.Equal(1, salesA!.InvoiceCount);
        Assert.Equal(105m, salesA.GrossRevenue);
        var salesB = await (await ownerB.GetAsync(salesRoute)).Content.ReadFromJsonAsync<SalesReportResponse>(JsonOpts);
        Assert.Equal(315m, salesB!.GrossRevenue);

        // ── Stock Movement Summary ──────────────────────────────────────────
        var stockA = await (await ownerA.GetAsync("/api/reports/stock-movement"))
            .Content.ReadFromJsonAsync<StockMovementSummaryResponse>(JsonOpts);
        var itemA = stockA!.Items.Single(i => i.Sku == fa.Sku);
        Assert.Equal(5, itemA.UnitsStockIn);
        Assert.Equal(10m, itemA.CurrentStockOnHand);
        Assert.DoesNotContain(stockA.Items, i => i.Sku == fb.Sku);

        // ── Product Analytics ────────────────────────────────────────────────
        var productsRoute = $"/api/reports/products?fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}&topN=10";
        var productsA = await (await ownerA.GetAsync(productsRoute)).Content.ReadFromJsonAsync<ProductAnalyticsResponse>(JsonOpts);
        var topA = productsA!.TopProducts.Single(p => p.ProductName == fa.ProductName);
        Assert.Equal(100m, topA.GrossRevenue);
        Assert.DoesNotContain(productsA.TopProducts, p => p.ProductName == fb.ProductName);

        // ── Customer Analytics ───────────────────────────────────────────────
        var customersRoute = $"/api/reports/customers?fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}&topN=10";
        var customersA = await (await ownerA.GetAsync(customersRoute)).Content.ReadFromJsonAsync<CustomerAnalyticsResponse>(JsonOpts);
        var custA = customersA!.TopCustomers.Single(c => c.CustomerId == fa.CustomerId.ToString());
        Assert.Equal(105m, custA.TotalSpend);
        Assert.DoesNotContain(customersA.TopCustomers, c => c.CustomerId == fb.CustomerId.ToString());

        // ── Tax / HSN (JSON only — no CSV check, per agreed scope) ───────────
        var taxRoute = $"/api/reports/tax-hsn?fromDate={wideFrom:yyyy-MM-dd}&toDate={wideTo:yyyy-MM-dd}";
        var taxA = await (await ownerA.GetAsync(taxRoute)).Content.ReadFromJsonAsync<TaxHsnReportResponse>(JsonOpts);
        var hsnRowA = taxA!.Rows.Single(r => r.HsnCode == fa.Hsn);
        Assert.Equal(100m, hsnRowA.TaxableAmount);
        Assert.Equal(5m, hsnRowA.GstAmount);
        Assert.DoesNotContain(taxA.Rows, r => r.HsnCode == fb.Hsn);

        // ── Supplier Payables (JSON only — no CSV check, per agreed scope) ──
        var payablesA = await (await ownerA.GetAsync("/api/reports/supplier-payables"))
            .Content.ReadFromJsonAsync<SupplierPayablesReportResponse>(JsonOpts);
        var supRowA = payablesA!.Rows.Single(r => r.SupplierCode == fa.SupplierCode);
        Assert.Equal(500m, supRowA.PayableBalance);
        Assert.DoesNotContain(payablesA.Rows, r => r.SupplierCode == fb.SupplierCode);

        // ── Inventory Valuation ──────────────────────────────────────────────
        var valuationA = await (await ownerA.GetAsync("/api/reports/inventory-valuation"))
            .Content.ReadFromJsonAsync<InventoryValuationReportResponse>(JsonOpts);
        var valRowA = valuationA!.Rows.Single(r => r.Sku == fa.Sku);
        Assert.Equal(10m, valRowA.SellableQuantity);
        Assert.Equal(60m, valRowA.AverageCost);
        Assert.Equal(600m, valRowA.SellableValue);
        Assert.DoesNotContain(valuationA.Rows, r => r.Sku == fb.Sku);

        // ── Margin ───────────────────────────────────────────────────────────
        var marginRoute = $"/api/reports/margin?fromDate={wideFrom:yyyy-MM-dd}&toDate={wideTo:yyyy-MM-dd}";
        var marginA = await (await ownerA.GetAsync(marginRoute)).Content.ReadFromJsonAsync<MarginReportResponse>(JsonOpts);
        Assert.Equal(100m, marginA!.KnownCostTaxableRevenue);
        Assert.Equal(60m, marginA.KnownCostOfGoodsSold);
        Assert.Equal(40m, marginA.KnownCostMargin);
        var marginB = await (await ownerB.GetAsync(marginRoute)).Content.ReadFromJsonAsync<MarginReportResponse>(JsonOpts);
        Assert.Equal(120m, marginB!.KnownCostMargin);
    }

    // ================================================================
    // Test 5 — UPI refund confirmation
    // Not revisited, not rerun. No pass/fail result is established for this
    // test method — see header for detail.
    // ================================================================
    [PostgreSqlC1Fact]
    public async Task ConfirmUpiRefund_RoleAndWorkflow_FailedRequestLeavesTransactionUnchanged()
    {
        var shop = await SeedShop();
        await using var db = NewDb(shop.TenantId);
        var (variantId, _) = await SeedVariantWithStock(db, shop.TenantId, 300m, 0m, qtyOnHand: 5m);

        var sale = new Sale
        {
            TenantId = shop.TenantId, CashierUserId = shop.CashierId,
            SubTotal = 300m, ItemDiscountTotal = 0m, InvoiceDiscountAmount = 0m,
            TaxableTotal = 300m, GstTotal = 0m, GrandTotal = 300m,
        };
        var saleItem = new SaleItem
        {
            TenantId = shop.TenantId, SaleId = sale.Id, ProductVariantId = variantId,
            Quantity = 1m, UnitPrice = 300m, GstRate = 0m, TaxInclusiveSnapshot = false,
            TaxableAmount = 300m, GstAmount = 0m, LineTotal = 300m, UnitCostSnapshot = 60m,
        };
        var saleReturn = new SaleReturn
        {
            TenantId = shop.TenantId, OriginalSaleId = sale.Id, ReturnReason = "Step2 UPI confirm fixture",
            Status = ReturnStatus.Refunded, TotalRefundableAmount = 300m, ProcessedByUserId = shop.CashierId,
        };
        var returnItem = new SaleReturnItem
        {
            TenantId = shop.TenantId, SaleReturnId = saleReturn.Id, OriginalSaleItemId = saleItem.Id,
            ProductVariantId = variantId, ReturnQuantity = 1m, UnitPrice = 300m, LineTotal = 300m,
        };
        var reservation = new RefundReservation
        {
            TenantId = shop.TenantId, SaleReturnItemId = returnItem.Id, ReservedQuantity = 1m,
            ReservedAmount = 300m, State = RefundReservationState.Settled,
            ReservedAt = DateTime.UtcNow, ResolvedAt = DateTime.UtcNow, ResolvedByUserId = shop.CashierId,
        };
        var refundTx = new RefundTransaction
        {
            TenantId = shop.TenantId, SaleReturnId = saleReturn.Id, RefundReservationId = reservation.Id,
            RefundMode = PaymentMode.UPI, RefundAmount = 300m,
            ReferenceNumber = "UPI-REF-" + Guid.NewGuid().ToString("N")[..8],
            ProcessedByUserId = shop.CashierId, RefundedAt = DateTime.UtcNow,
            ConfirmationStatus = RefundConfirmationStatus.PendingConfirmation,
        };
        db.Sales.Add(sale); db.SaleItems.Add(saleItem); db.SaleReturns.Add(saleReturn);
        db.SaleReturnItems.Add(returnItem); db.RefundReservations.Add(reservation);
        db.RefundTransactions.Add(refundTx);
        await db.SaveChangesAsync();

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Client().PostAsJsonAsync("/api/returns/confirm-upi-refund", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Client(Token(shop.CashierId, "Cashier", shop.TenantId))
                .PostAsJsonAsync("/api/returns/confirm-upi-refund", new
                {
                    refundTransactionId = refundTx.Id, targetStatus = "Confirmed", note = "cashier attempt",
                })).StatusCode);

        var manager = Client(Token(shop.ManagerId, "StoreManager", shop.TenantId));
        var confirmRes = await manager.PostAsJsonAsync("/api/returns/confirm-upi-refund", new
        {
            refundTransactionId = refundTx.Id, targetStatus = "Confirmed",
            note = "UPI app shows credit, reference matches",
        });
        Assert.Equal(HttpStatusCode.OK, confirmRes.StatusCode);
        var confirmed = await confirmRes.Content.ReadFromJsonAsync<ConfirmUpiRefund_Response>(JsonOpts);
        Assert.Equal(RefundConfirmationStatus.Confirmed, confirmed!.ConfirmationStatus);

        db.ChangeTracker.Clear();
        var afterConfirm = await db.RefundTransactions.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(t => t.Id == refundTx.Id);
        Assert.Equal(RefundConfirmationStatus.Confirmed, afterConfirm.ConfirmationStatus);
        Assert.NotNull(afterConfirm.ConfirmedAt);
        Assert.Equal(shop.ManagerId, afterConfirm.ConfirmedByUserId);
        Assert.Equal("UPI app shows credit, reference matches", afterConfirm.ConfirmationNote);

        var secondAttempt = await manager.PostAsJsonAsync("/api/returns/confirm-upi-refund", new
        {
            refundTransactionId = refundTx.Id, targetStatus = "FailedConfirmation",
            note = "trying to flip a terminal status",
        });
        Assert.Equal(HttpStatusCode.BadRequest, secondAttempt.StatusCode);

        var afterFailedAttempt = await db.RefundTransactions.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(t => t.Id == refundTx.Id);
        Assert.Equal(afterConfirm.ConfirmationStatus, afterFailedAttempt.ConfirmationStatus);
        Assert.Equal(afterConfirm.ConfirmedAt, afterFailedAttempt.ConfirmedAt);
        Assert.Equal(afterConfirm.ConfirmedByUserId, afterFailedAttempt.ConfirmedByUserId);
        Assert.Equal(afterConfirm.ConfirmationNote, afterFailedAttempt.ConfirmationNote);
    }

    // ================================================================
    // Test 6 — Exchange HTTP idempotency
    // Workflow previously validated; this method itself is unrun — see header.
    // ================================================================
    [PostgreSqlC1Fact]
    public async Task ProcessExchange_Http_IdempotentReplay_And_ConflictOnChangedPayload()
    {
        var shop = await SeedShop();
        await using var db = NewDb(shop.TenantId);

        var (replacementVariantId, _) = await SeedVariantWithStock(db, shop.TenantId, 100m, 0m, qtyOnHand: 10m);
        var (originalVariantId, _) = await SeedVariantWithStock(db, shop.TenantId, 100m, 0m, qtyOnHand: 5m);

        var sale = new Sale
        {
            TenantId = shop.TenantId, CashierUserId = shop.CashierId,
            SubTotal = 100m, ItemDiscountTotal = 0m, InvoiceDiscountAmount = 0m,
            TaxableTotal = 100m, GstTotal = 0m, GrandTotal = 100m,
        };
        var saleItem = new SaleItem
        {
            TenantId = shop.TenantId, SaleId = sale.Id, ProductVariantId = originalVariantId,
            Quantity = 1m, UnitPrice = 100m, GstRate = 0m, TaxInclusiveSnapshot = false,
            TaxableAmount = 100m, GstAmount = 0m, LineTotal = 100m, UnitCostSnapshot = 60m,
        };
        db.Sales.Add(sale);
        db.SaleItems.Add(saleItem);
        await db.SaveChangesAsync();

        var cashier = Client(Token(shop.CashierId, "Cashier", shop.TenantId));
        var idempotencyKey = "exch-step2-" + Guid.NewGuid().ToString("N");

        object Body(string? notes = null) => new
        {
            originalSaleId = sale.Id,
            returnItems = new[] { new { saleItemId = saleItem.Id, returnQuantity = 1m } },
            replacementProductVariantId = replacementVariantId,
            replacementQuantity = 1m,
            returnReason = "Wrong size exchange - Step2 idempotency test",
            notes,
        };

        HttpRequestMessage Req(object body, string key) => new(HttpMethod.Post, "/api/returns/exchange")
        {
            Content = JsonContent.Create(body),
            Headers = { { "Idempotency-Key", key } },
        };

        var first = await cashier.SendAsync(Req(Body(), idempotencyKey));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstData = await first.Content.ReadFromJsonAsync<ProcessExchange_Response>(JsonOpts);
        Assert.False(firstData!.IsReplay);

        var replay = await cashier.SendAsync(Req(Body(), idempotencyKey));
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.True(replay.Headers.TryGetValues("Idempotent-Replayed", out var replayedHeader));
        Assert.Equal("true", replayedHeader!.Single());
        var replayData = await replay.Content.ReadFromJsonAsync<ProcessExchange_Response>(JsonOpts);
        Assert.Equal(firstData.SaleReturnId, replayData!.SaleReturnId);
        Assert.Equal(firstData.ExchangeTransactionId, replayData.ExchangeTransactionId);
        Assert.Equal(firstData.ReplacementSaleId, replayData.ReplacementSaleId);

        var conflict = await cashier.SendAsync(Req(Body(notes: "a different request"), idempotencyKey));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("operation_key_conflict", await conflict.Content.ReadAsStringAsync());

        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.SaleReturns.IgnoreQueryFilters().CountAsync(r => r.OriginalSaleId == sale.Id));
        Assert.Equal(1, await db.ExchangeTransactions.IgnoreQueryFilters()
            .CountAsync(e => e.Id == firstData.ExchangeTransactionId));
        Assert.Equal(1, await db.Sales.IgnoreQueryFilters().CountAsync(s => s.Id == firstData.ReplacementSaleId));
    }
}
