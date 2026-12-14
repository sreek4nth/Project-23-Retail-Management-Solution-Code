// C4 VAL-SEC-01 (role authorization) and VAL-SEC-02 (tenant isolation) at the
// HTTP level: real requests through the hosted API - JWT bearer authentication,
// TenantResolverMiddleware, role policies, controllers, handlers, PostgreSQL.
// Handler tests cannot prove these: they bypass the pipeline that enforces them.
//
// Tokens are minted with the app's own IJwtService against a test signing key, for
// users and tenants seeded in boutiquepos_c1 (fresh random tenants per test).

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public sealed class SecurityApiFactory : WebApplicationFactory<Program>
{
    // Test-only signing key (never used outside this process).
    public const string TestJwtSecret = "valsec-test-signing-key-0123456789-abcdefghijklmnop";

    public SecurityApiFactory()
    {
        // Read by Program at service registration (AddInfrastructure), so it must be
        // in the process environment before the host is built.
        Environment.SetEnvironmentVariable("Jwt__Secret", TestJwtSecret);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "BoutiquePOS");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Jwt:Secret", TestJwtSecret);
        builder.UseSetting("Jwt:Issuer", "BoutiquePOS");
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        if (!string.IsNullOrWhiteSpace(cs))
            builder.UseSetting("ConnectionStrings:DefaultConnection", cs);
    }
}

public class C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests : IClassFixture<SecurityApiFactory>
{
    private readonly SecurityApiFactory _factory;

    public C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests(SecurityApiFactory factory) => _factory = factory;

    // -- seeding (direct to boutiquepos_c1) ------------------------------------

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        var t = new TenantContext();
        t.SetTenant(tenantId, "valsec");
        return new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, t);
    }

    private sealed record Shop(Guid TenantId, string Slug, Guid CashierId, Guid ManagerId, Guid OwnerId,
        string ManagerEmail, string ManagerPin);

    private static async Task<Shop> SeedShop(bool active = true)
    {
        var tenantId = Guid.NewGuid();
        var slug = "valsec-" + tenantId.ToString("N")[..10];
        await using var db = NewDb(tenantId);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "VAL-SEC " + slug, Slug = slug, IsActive = active });
        var hasher = new PasswordHasher();
        User U(UserRole role, string prefix, string? pin = null) => new()
        {
            TenantId = tenantId, Email = $"{prefix}-{Guid.NewGuid():N}@valsec.example", PasswordHash = "x",
            FullName = $"{prefix} {slug}", Role = role, IsActive = true,
            PinHash = pin is null ? null : hasher.Hash(pin), PinSetAt = pin is null ? null : DateTime.UtcNow,
        };
        var cashier = U(UserRole.Cashier, "cashier");
        var manager = U(UserRole.StoreManager, "manager", "2580");
        var owner   = U(UserRole.BoutiqueOwner, "owner");
        db.Users.AddRange(cashier, manager, owner);
        await db.SaveChangesAsync();
        return new Shop(tenantId, slug, cashier.Id, manager.Id, owner.Id, manager.Email, "2580");
    }

    private string Token(Guid userId, string role, Guid tenantId)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtService>()
            .GenerateToken(userId, $"{userId:N}@valsec.example", role, tenantId);
    }

    private HttpClient Client(string? bearer = null, string? slugHeader = null)
    {
        var c = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (bearer is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (slugHeader is not null) c.DefaultRequestHeaders.Add("X-Tenant-Slug", slugHeader);
        return c;
    }

    private static readonly StringContent EmptyJson = new("{}", System.Text.Encoding.UTF8, "application/json");

    // -- VAL-SEC-01: authentication and role authorization -----------------------

    [PostgreSqlC1Fact]
    public async Task NoToken_ApiRequestIsRejected_401()
    {
        var res = await Client().GetAsync("/api/shifts/current");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [PostgreSqlC1Fact]
    public async Task TokenSignedWithAnotherKey_IsRejected_401()
    {
        var shop = await SeedShop();
        var key = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
            System.Text.Encoding.UTF8.GetBytes("attacker-chosen-key-0123456789-abcdefghijklmnopqrstuv"));
        var forged = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(
            new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
                issuer: "BoutiquePOS", audience: "BoutiquePOS",
                claims: new[]
                {
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, shop.CashierId.ToString()),
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, "BoutiqueOwner"),
                    new System.Security.Claims.Claim("tenantId", shop.TenantId.ToString()),
                },
                expires: DateTime.UtcNow.AddMinutes(10),
                signingCredentials: new Microsoft.IdentityModel.Tokens.SigningCredentials(
                    key, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256)));

        var res = await Client(forged).GetAsync("/api/shifts/current");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [PostgreSqlC1Fact]
    public async Task Cashier_IsForbidden_FromManagerAndOwnerEndpoints_403()
    {
        var shop = await SeedShop();
        var c = Client(Token(shop.CashierId, "Cashier", shop.TenantId));

        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/inventory/ledger")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/inventory/valuation")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/returns/resolve-refund", EmptyJson)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/manager-approval/set-pin", EmptyJson)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/inventory/adjustments", EmptyJson)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/gst-config", EmptyJson)).StatusCode);

        // Seed a real Unknown reservation so the authorization check also proves
        // that a Cashier cannot resolve it or create a refund transaction.
        var suffix = Guid.NewGuid().ToString("N");
        await using var db = NewDb(shop.TenantId);

        var category = new BoutiquePOS.Domain.Entities.Catalog.Category
        {
            TenantId = shop.TenantId,
            Name = "C4CashierAuthCat-" + suffix
        };
        var product = new BoutiquePOS.Domain.Entities.Catalog.Product
        {
            TenantId = shop.TenantId,
            Name = "C4CashierAuthProd-" + suffix,
            ProductCode = "C4CA-" + suffix,
            CategoryId = category.Id,
            GstRate = 18m,
            IsActive = true
        };
        var variant = new BoutiquePOS.Domain.Entities.Catalog.ProductVariant
        {
            TenantId = shop.TenantId,
            ProductId = product.Id,
            Sku = "C4CA-SKU-" + suffix,
            SellingPrice = 100m,
            IsActive = true
        };
        var sale = new BoutiquePOS.Domain.Entities.Billing.Sale
        {
            TenantId = shop.TenantId,
            CashierUserId = shop.CashierId,
            SubTotal = 300m,
            ItemDiscountTotal = 0m,
            InvoiceDiscountAmount = 0m,
            TaxableTotal = 300m,
            GstTotal = 0m,
            GrandTotal = 300m
        };
        var saleItem = new BoutiquePOS.Domain.Entities.Billing.SaleItem
        {
            TenantId = shop.TenantId,
            SaleId = sale.Id,
            ProductVariantId = variant.Id,
            Quantity = 3m,
            UnitPrice = 100m,
            LineTotal = 300m,
            UnitCostSnapshot = 60m,
            GstRate = 18m,
            GstAmount = 0m,
            TaxableAmount = 300m,
            TaxInclusiveSnapshot = false
        };
        var saleReturn = new BoutiquePOS.Domain.Entities.Returns.SaleReturn
        {
            TenantId = shop.TenantId,
            OriginalSaleId = sale.Id,
            ReturnReason = "Cashier authorization test " + suffix,
            Status = BoutiquePOS.Domain.Enums.ReturnStatus.Pending,
            TotalRefundableAmount = 200m,
            ProcessedByUserId = shop.CashierId
        };
        var returnItem = new BoutiquePOS.Domain.Entities.Returns.SaleReturnItem
        {
            TenantId = shop.TenantId,
            SaleReturnId = saleReturn.Id,
            OriginalSaleItemId = saleItem.Id,
            ProductVariantId = variant.Id,
            ReturnQuantity = 2m,
            UnitPrice = 100m,
            LineTotal = 200m
        };
        var reservation = new BoutiquePOS.Domain.Entities.Returns.RefundReservation
        {
            TenantId = shop.TenantId,
            SaleReturnItemId = returnItem.Id,
            ReservedQuantity = 2m,
            ReservedAmount = 200m,
            State = BoutiquePOS.Domain.Enums.RefundReservationState.Unknown,
            ReservedAt = DateTime.UtcNow.AddMinutes(-2)
        };

        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.Sales.Add(sale);
        db.SaleItems.Add(saleItem);
        db.SaleReturns.Add(saleReturn);
        db.SaleReturnItems.Add(returnItem);
        db.RefundReservations.Add(reservation);
        await db.SaveChangesAsync();

        var validResolveRequest = await c.PostAsJsonAsync(
            "/api/returns/resolve-refund",
            new
            {
                refundReservationId = reservation.Id,
                targetState = 1,
                resolutionReason = "Cashier attempts unauthorized refund resolution",
                refundMode = 0
            });

        Assert.Equal(HttpStatusCode.Forbidden, validResolveRequest.StatusCode);

        db.ChangeTracker.Clear();

        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservation.Id);

        var refundCount = await db.RefundTransactions
            .IgnoreQueryFilters()
            .CountAsync(t => t.SaleReturnId == saleReturn.Id);

        Assert.Equal(BoutiquePOS.Domain.Enums.RefundReservationState.Unknown, after.State);
        Assert.Null(after.ResolvedAt);
        Assert.Equal(0, refundCount);
    }

    [PostgreSqlC1Fact]
    public async Task Manager_IsForbidden_FromOwnerEndpoint_ButAllowedOnManagerEndpoint()
    {
        var shop = await SeedShop();
        var c = Client(Token(shop.ManagerId, "StoreManager", shop.TenantId));

        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/gst-config", EmptyJson)).StatusCode);

        var ledger = await c.GetAsync("/api/inventory/ledger");
        Assert.NotEqual(HttpStatusCode.Unauthorized, ledger.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, ledger.StatusCode);

        // Verify StoreManager authorization on the exact Unknown-refund resolution endpoint.
        var resolveRefund = await c.PostAsync("/api/returns/resolve-refund", EmptyJson);
        Assert.NotEqual(HttpStatusCode.Unauthorized, resolveRefund.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, resolveRefund.StatusCode);
    }

    [PostgreSqlC1Fact]
    public async Task Cashier_OpensOwnShift_ButCannotOpenOneForAnotherCashier()
    {
        var shop = await SeedShop();
        var c = Client(Token(shop.CashierId, "Cashier", shop.TenantId));

        Assert.Equal(HttpStatusCode.NoContent, (await c.GetAsync("/api/shifts/current")).StatusCode);

        var forOther = await c.PostAsJsonAsync("/api/shifts", new { cashierUserId = shop.ManagerId, openingFloat = 100m });
        Assert.Equal(HttpStatusCode.BadRequest, forOther.StatusCode);
        Assert.Contains("shift_open_forbidden", await forOther.Content.ReadAsStringAsync());

        var own = await c.PostAsJsonAsync("/api/shifts", new { openingFloat = 100m });
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/shifts/current")).StatusCode);
    }

    // -- C4 export endpoint authorization -----------------------------------------

    [PostgreSqlC1Fact]
    public async Task Cashier_CannotDownloadCatalogOrReportCsvExports_403()
    {
        var shop = await SeedShop();
        var c = Client(Token(shop.CashierId, "Cashier", shop.TenantId));

        Assert.Equal(HttpStatusCode.Forbidden,
            (await c.GetAsync("/api/catalog/export/master")).StatusCode);

        var reportExports = new[]
        {
            "/api/reports/tax-hsn?fromDate=2026-11-19&toDate=2026-11-19&format=csv",
            "/api/reports/customer-balances?format=csv",
            "/api/reports/supplier-payables?format=csv",
            "/api/reports/inventory-valuation?format=csv",
            "/api/reports/margin?fromDate=2026-11-19&toDate=2026-11-19&format=csv",
        };

        foreach (var route in reportExports)
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(route)).StatusCode);
    }

    [PostgreSqlC1Fact]
    public async Task Manager_CanDownloadCatalogButCannotDownloadOwnerReportCsvExports()
    {
        var shop = await SeedShop();
        var c = Client(Token(shop.ManagerId, "StoreManager", shop.TenantId));

        // RequireManager includes StoreManager.
        Assert.Equal(HttpStatusCode.OK,
            (await c.GetAsync("/api/catalog/export/master")).StatusCode);

        // ReportsController has the class-level RequireOwner policy.
        var reportExports = new[]
        {
            "/api/reports/tax-hsn?fromDate=2026-11-19&toDate=2026-11-19&format=csv",
            "/api/reports/customer-balances?format=csv",
            "/api/reports/supplier-payables?format=csv",
            "/api/reports/inventory-valuation?format=csv",
            "/api/reports/margin?fromDate=2026-11-19&toDate=2026-11-19&format=csv",
        };

        foreach (var route in reportExports)
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(route)).StatusCode);
    }
    // -- VAL-SEC-02: tenant isolation ---------------------------------------------

    [PostgreSqlC1Fact]
    public async Task TokenForUnknownOrInactiveTenant_IsRejected_403()
    {
        var inactive = await SeedShop(active: false);
        var unknownTenant = Guid.NewGuid();

        var r1 = await Client(Token(Guid.NewGuid(), "BoutiqueOwner", unknownTenant)).GetAsync("/api/shifts/current");
        Assert.Equal(HttpStatusCode.Forbidden, r1.StatusCode);

        var r2 = await Client(Token(inactive.OwnerId, "BoutiqueOwner", inactive.TenantId)).GetAsync("/api/shifts/current");
        Assert.Equal(HttpStatusCode.Forbidden, r2.StatusCode);
    }

    [PostgreSqlC1Fact]
    public async Task TenantSlugHeader_ThatDoesNotMatchToken_IsRejected_403()
    {
        var a = await SeedShop();
        var b = await SeedShop();
        var res = await Client(Token(a.OwnerId, "BoutiqueOwner", a.TenantId), slugHeader: b.Slug)
            .GetAsync("/api/shifts/current");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [PostgreSqlC1Fact]
    public async Task ShopA_CannotReadShopB_Customer_ByIdOrInList()
    {
        var a = await SeedShop();
        var b = await SeedShop();
        var bName = "VALSEC-B-" + Guid.NewGuid().ToString("N")[..10];
        Guid bCustomerId;
        await using (var db = NewDb(b.TenantId))
        {
            var cust = new BoutiquePOS.Domain.Entities.Customer.Customer
            {
                TenantId = b.TenantId, Name = bName, MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true,
            };
            db.Customers.Add(cust);
            await db.SaveChangesAsync();
            bCustomerId = cust.Id;
        }

        var c = Client(Token(a.OwnerId, "BoutiqueOwner", a.TenantId));

        var byId = await c.GetAsync($"/api/customers/{bCustomerId}");
        Assert.False(byId.IsSuccessStatusCode, $"Shop A read shop B's customer: {(int)byId.StatusCode}");
        Assert.DoesNotContain(bName, await byId.Content.ReadAsStringAsync());

        var history = await c.GetAsync($"/api/customers/{bCustomerId}/spending-summary");
        Assert.DoesNotContain(bName, await history.Content.ReadAsStringAsync());

        var list = await c.GetAsync($"/api/customers?searchTerm={bName}");
        Assert.DoesNotContain(bName, await list.Content.ReadAsStringAsync());

        // Control: shop B's own owner does see it, so the probe would have caught a leak.
        var own = await Client(Token(b.OwnerId, "BoutiqueOwner", b.TenantId)).GetAsync($"/api/customers/{bCustomerId}");
        Assert.True(own.IsSuccessStatusCode);
        Assert.Contains(bName, await own.Content.ReadAsStringAsync());
    }

    [PostgreSqlC1Fact]
    public async Task ShopA_CannotCloseShopB_Shift()
    {
        var a = await SeedShop();
        var b = await SeedShop();
        Guid bShiftId;
        await using (var db = NewDb(b.TenantId))
        {
            var shift = new Shift
            {
                TenantId = b.TenantId, StoreId = b.TenantId, CashierUserId = b.CashierId, OpenedByUserId = b.CashierId,
                OpenedAt = DateTime.UtcNow, BusinessDate = DateOnly.FromDateTime(DateTime.UtcNow),
                OpeningFloat = 500m, Status = ShiftStatus.Open,
            };
            db.Shifts.Add(shift);
            await db.SaveChangesAsync();
            bShiftId = shift.Id;
        }

        var res = await Client(Token(a.ManagerId, "StoreManager", a.TenantId))
            .PostAsJsonAsync($"/api/shifts/{bShiftId}/close", new { countedCash = 0m, varianceReason = "x" });
        Assert.False(res.IsSuccessStatusCode, $"Shop A closed shop B's shift: {(int)res.StatusCode}");

        await using var check = NewDb(b.TenantId);
        var after = await check.Shifts.AsNoTracking().FirstAsync(s => s.Id == bShiftId);
        Assert.Equal(ShiftStatus.Open, after.Status);
        Assert.False(await check.ShiftCloses.IgnoreQueryFilters().AnyAsync(sc => sc.ShiftId == bShiftId));
    }

    // NEW-5 at the HTTP level: a manager from another shop cannot approve here.
    [PostgreSqlC1Fact]
    public async Task ShopA_Cashier_CannotGetApprovalFrom_ShopB_Manager()
    {
        var a = await SeedShop();
        var b = await SeedShop();

        var res = await Client(Token(a.CashierId, "Cashier", a.TenantId))
            .PostAsJsonAsync("/api/manager-approval/verify-pin", new
            {
                managerEmail = b.ManagerEmail,
                pin = b.ManagerPin,
                items = Array.Empty<object>(),
                acknowledgedGrandTotal = 0m,
            });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("Manager not found", await res.Content.ReadAsStringAsync());

        await using var db = NewDb(a.TenantId);
        Assert.False(await db.ApprovalTokens.IgnoreQueryFilters().AnyAsync(t => t.CashierUserId == a.CashierId));

        // Control: shop A's cashier with shop B's manager fails; shop B's own cashier succeeds.
        var own = await Client(Token(b.CashierId, "Cashier", b.TenantId))
            .PostAsJsonAsync("/api/manager-approval/verify-pin", new
            {
                managerEmail = b.ManagerEmail, pin = b.ManagerPin,
                items = Array.Empty<object>(), acknowledgedGrandTotal = 0m,
            });
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
    }

    // -- A02-F01: Close/RecordCashMovement ownership -> 403, tenant isolation ----

    // SeedShop() seeds exactly one Cashier per shop; these two tests need a
    // second, distinct cashier in the SAME tenant as the shift's owner, so a
    // small additive helper - SeedShop() itself is shared by many other tests
    // and is not touched.
    private static async Task<Guid> SeedExtraCashierAsync(Guid tenantId)
    {
        await using var db = NewDb(tenantId);
        var user = new User
        {
            TenantId = tenantId,
            Email = $"cashier2-{Guid.NewGuid():N}@valsec.example",
            PasswordHash = "x",
            FullName = "Second Cashier",
            Role = UserRole.Cashier,
            IsActive = true,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static async Task<Guid> SeedOpenShiftAsync(Guid tenantId, Guid cashierId, decimal openingFloat = 500m)
    {
        await using var db = NewDb(tenantId);
        var shift = new Shift
        {
            TenantId = tenantId, StoreId = tenantId, CashierUserId = cashierId, OpenedByUserId = cashierId,
            OpenedAt = DateTime.UtcNow, BusinessDate = DateOnly.FromDateTime(DateTime.UtcNow),
            OpeningFloat = openingFloat, Status = ShiftStatus.Open,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift.Id;
    }

    [PostgreSqlC1Fact]
    public async Task Cashier_CannotCloseAnotherCashiersShift_403_NoSideEffects()
    {
        var shop = await SeedShop();
        var otherCashierId = await SeedExtraCashierAsync(shop.TenantId);
        var shiftId = await SeedOpenShiftAsync(shop.TenantId, shop.CashierId, openingFloat: 500m);

        var res = await Client(Token(otherCashierId, "Cashier", shop.TenantId))
            .PostAsJsonAsync($"/api/shifts/{shiftId}/close", new { countedCash = 500m });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Contains("shift_close_forbidden", await res.Content.ReadAsStringAsync());

        await using var check = NewDb(shop.TenantId);
        var shift = await check.Shifts.AsNoTracking().FirstAsync(s => s.Id == shiftId);
        Assert.Equal(ShiftStatus.Open, shift.Status);
        Assert.Null(shift.ClosedAt);
        Assert.Null(shift.CurrentCloseId);
        Assert.False(await check.ShiftCloses.IgnoreQueryFilters().AnyAsync(sc => sc.ShiftId == shiftId));
        Assert.Equal(0, await check.AuditLogs.IgnoreQueryFilters()
            .CountAsync(a => a.TenantId == shop.TenantId && a.Action == AuditAction.ShiftClosed));
    }

    [PostgreSqlC1Fact]
    public async Task Cashier_CannotRecordCashMovementOnAnotherCashiersShift_403_NoSideEffects()
    {
        var shop = await SeedShop();
        var otherCashierId = await SeedExtraCashierAsync(shop.TenantId);
        var shiftId = await SeedOpenShiftAsync(shop.TenantId, shop.CashierId, openingFloat: 500m);

        var res = await Client(Token(otherCashierId, "Cashier", shop.TenantId))
            .PostAsJsonAsync($"/api/shifts/{shiftId}/cash-movements",
                new { type = "PaidIn", reason = "MiscDeposit", amount = 25.00m });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Contains("cash_movement_forbidden", await res.Content.ReadAsStringAsync());

        await using var check = NewDb(shop.TenantId);
        Assert.Equal(0, await check.CashMovements.IgnoreQueryFilters().CountAsync(m => m.ShiftId == shiftId));
        Assert.Equal(0, await check.AuditLogs.IgnoreQueryFilters()
            .CountAsync(a => a.TenantId == shop.TenantId && a.Action == AuditAction.CashMovementRecorded));
        var shift = await check.Shifts.AsNoTracking().FirstAsync(s => s.Id == shiftId);
        Assert.Equal(ShiftStatus.Open, shift.Status);
    }

    [PostgreSqlC1Fact]
    public async Task Manager_CanCloseAnotherCashiersShift_200()
    {
        var shop = await SeedShop();
        var shiftId = await SeedOpenShiftAsync(shop.TenantId, shop.CashierId, openingFloat: 500m);

        var res = await Client(Token(shop.ManagerId, "StoreManager", shop.TenantId))
            .PostAsJsonAsync($"/api/shifts/{shiftId}/close", new { countedCash = 500m });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        await using var check = NewDb(shop.TenantId);
        var shift = await check.Shifts.AsNoTracking().FirstAsync(s => s.Id == shiftId);
        Assert.Equal(ShiftStatus.Closed, shift.Status);
        Assert.Equal(shop.ManagerId, shift.ClosedByUserId);
        Assert.True(await check.ShiftCloses.AnyAsync(sc => sc.ShiftId == shiftId));
        Assert.True(await check.AuditLogs.AnyAsync(a => a.TenantId == shop.TenantId && a.Action == AuditAction.ShiftClosed));
    }

    [PostgreSqlC1Fact]
    public async Task Manager_CanRecordCashMovementOnAnotherCashiersShift_200()
    {
        var shop = await SeedShop();
        var shiftId = await SeedOpenShiftAsync(shop.TenantId, shop.CashierId, openingFloat: 500m);

        var res = await Client(Token(shop.ManagerId, "StoreManager", shop.TenantId))
            .PostAsJsonAsync($"/api/shifts/{shiftId}/cash-movements",
                new { type = "PaidIn", reason = "MiscDeposit", amount = 25.00m });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        await using var check = NewDb(shop.TenantId);
        Assert.Equal(1, await check.CashMovements.CountAsync(m => m.ShiftId == shiftId));
        Assert.True(await check.AuditLogs.AnyAsync(a => a.TenantId == shop.TenantId && a.Action == AuditAction.CashMovementRecorded));
    }

    [PostgreSqlC1Fact]
    public async Task ShopA_Manager_CannotCloseShopB_Shift_TenantIsolationHolds()
    {
        var a = await SeedShop();
        var b = await SeedShop();
        var bShiftId = await SeedOpenShiftAsync(b.TenantId, b.CashierId, openingFloat: 500m);

        var res = await Client(Token(a.ManagerId, "StoreManager", a.TenantId))
            .PostAsJsonAsync($"/api/shifts/{bShiftId}/close", new { countedCash = 500m });

        Assert.False(res.IsSuccessStatusCode, $"Shop A closed shop B's shift: {(int)res.StatusCode}");

        await using var check = NewDb(b.TenantId);
        var shift = await check.Shifts.AsNoTracking().FirstAsync(s => s.Id == bShiftId);
        Assert.Equal(ShiftStatus.Open, shift.Status);
        Assert.False(await check.ShiftCloses.IgnoreQueryFilters().AnyAsync(sc => sc.ShiftId == bShiftId));
    }

    [PostgreSqlC1Fact]
    public async Task ShopA_Manager_CannotRecordCashMovementOnShopB_Shift_TenantIsolationHolds()
    {
        var a = await SeedShop();
        var b = await SeedShop();
        var bShiftId = await SeedOpenShiftAsync(b.TenantId, b.CashierId, openingFloat: 500m);

        var res = await Client(Token(a.ManagerId, "StoreManager", a.TenantId))
            .PostAsJsonAsync($"/api/shifts/{bShiftId}/cash-movements",
                new { type = "PaidIn", reason = "MiscDeposit", amount = 25.00m });

        Assert.False(res.IsSuccessStatusCode,
            $"Shop A recorded a cash movement on shop B's shift: {(int)res.StatusCode}");

        await using var check = NewDb(b.TenantId);
        Assert.Equal(0, await check.CashMovements.IgnoreQueryFilters().CountAsync(m => m.ShiftId == bShiftId));
    }

    // -- A02-F01 follow-up: unrelated validation failures still return 400 -----
    // Closes the gap flagged in the read-only A02-F01 final verification: the
    // ownership-code -> 403 mapping in ShiftsController.FromResult is pinned by
    // the tests above, but nothing at the HTTP level pinned the fallthrough-to-
    // 400 behavior for a same-tenant, non-ownership failure on either action.

    [PostgreSqlC1Fact]
    public async Task Close_VarianceWithoutReason_Returns400WithVarianceReasonRequiredCode()
    {
        var shop = await SeedShop();
        var shiftId = await SeedOpenShiftAsync(shop.TenantId, shop.CashierId, openingFloat: 500m);

        var res = await Client(Token(shop.CashierId, "Cashier", shop.TenantId))
            .PostAsJsonAsync($"/api/shifts/{shiftId}/close", new { countedCash = 400m });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("variance_reason_required", await res.Content.ReadAsStringAsync());

        await using var check = NewDb(shop.TenantId);
        var shift = await check.Shifts.AsNoTracking().FirstAsync(s => s.Id == shiftId);
        Assert.Equal(ShiftStatus.Open, shift.Status);
        Assert.False(await check.ShiftCloses.IgnoreQueryFilters().AnyAsync(sc => sc.ShiftId == shiftId));
    }

    [PostgreSqlC1Fact]
    public async Task RecordCashMovement_OtherReasonWithoutDetail_Returns400()
    {
        var shop = await SeedShop();
        var shiftId = await SeedOpenShiftAsync(shop.TenantId, shop.CashierId, openingFloat: 500m);

        var res = await Client(Token(shop.CashierId, "Cashier", shop.TenantId))
            .PostAsJsonAsync($"/api/shifts/{shiftId}/cash-movements",
                new { type = "PaidIn", reason = "Other", amount = 25.00m });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("Reason detail is required", await res.Content.ReadAsStringAsync());

        await using var check = NewDb(shop.TenantId);
        Assert.Equal(0, await check.CashMovements.IgnoreQueryFilters().CountAsync(m => m.ShiftId == shiftId));
    }
}
