// C4 final run (09 Dec 2026) — G-05, maintainer decision "AUTHORIZATION POLICY
// CONFIRMED": supplier bill posting, supplier payment posting, customer
// collection posting (and its reversal), customer credit-limit request and
// modification, purchase return posting and credit sales are Owner/Manager
// only, enforced at the API. A cashier must not be able to bypass this with
// direct requests. Positive controls prove owner and manager still get past
// authorization (any status other than 401/403), and that a cashier's ordinary
// (non-credit) sale is still not forbidden.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class C4_G05_FinancialAuthorization_HttpTests : IClassFixture<SecurityApiFactory>
{
    private readonly SecurityApiFactory _factory;
    public C4_G05_FinancialAuthorization_HttpTests(SecurityApiFactory factory) => _factory = factory;

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        var t = new TenantContext();
        t.SetTenant(tenantId, "g05");
        return new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, t);
    }

    private sealed record Shop(Guid TenantId, Guid CashierId, Guid ManagerId, Guid OwnerId);

    private static async Task<Shop> SeedShop()
    {
        var tenantId = Guid.NewGuid();
        var slug = "g05-" + tenantId.ToString("N")[..10];
        await using var db = NewDb(tenantId);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "G05 " + slug, Slug = slug, IsActive = true });
        User U(UserRole role, string prefix) => new()
        {
            TenantId = tenantId, Email = $"{prefix}-{Guid.NewGuid():N}@g05.example", PasswordHash = "x",
            FullName = $"{prefix} {slug}", Role = role, IsActive = true,
        };
        var cashier = U(UserRole.Cashier, "cashier");
        var manager = U(UserRole.StoreManager, "manager");
        var owner   = U(UserRole.BoutiqueOwner, "owner");
        db.Users.AddRange(cashier, manager, owner);
        await db.SaveChangesAsync();
        return new Shop(tenantId, cashier.Id, manager.Id, owner.Id);
    }

    private HttpClient Client(Guid userId, string role, Guid tenantId)
    {
        string token;
        using (var scope = _factory.Services.CreateScope())
            token = scope.ServiceProvider.GetRequiredService<IJwtService>()
                .GenerateToken(userId, $"{userId:N}@g05.example", role, tenantId);
        var c = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    // Every restricted endpoint. Bodies are deliberately empty/minimal: the
    // authorization filter runs before model binding, so a forbidden caller gets
    // 403 without the request ever reaching validation or a handler.
    private static IEnumerable<(string Method, string Path)> Restricted()
    {
        var id = Guid.NewGuid();
        yield return ("GET",  $"/api/supplier-bills?supplierId={id}");
        yield return ("POST", "/api/supplier-bills");
        yield return ("POST", "/api/supplier-bills/issue-discrepancy-token");
        yield return ("POST", "/api/supplier-bills/approve-discrepancy");
        yield return ("POST", "/api/supplier-payments");
        yield return ("POST", "/api/collections");
        yield return ("POST", $"/api/collections/{id}/issue-reversal-token");
        yield return ("POST", $"/api/collections/{id}/reverse");
        yield return ("POST", "/api/credit-limits");
        yield return ("POST", $"/api/credit-limits/{id}/issue-token");
        yield return ("POST", $"/api/credit-limits/{id}/approve");
        yield return ("POST", $"/api/credit-limits/{id}/reject");
        yield return ("GET",  "/api/credit-limits/pending");
        yield return ("POST", "/api/purchase-returns");
        yield return ("GET", "/api/purchase-returns?goodsReceiptId=" + Guid.Empty);   // G-04 read model
        // G-01 customer opening due (Owner/Manager per the same decision).
        yield return ("GET",  $"/api/customers/{id}/opening-balance");
        yield return ("POST", $"/api/customers/{id}/opening-balance");
        yield return ("POST", $"/api/customers/{id}/opening-balance/{Guid.NewGuid()}/reverse");
    }

    private static Task<HttpResponseMessage> Send(HttpClient c, string method, string path) =>
        method == "GET" ? c.GetAsync(path) : c.PostAsJsonAsync(path, new { });

    [PostgreSqlC1Fact]
    public async Task Cashier_IsForbidden_OnEveryRestrictedFinancialEndpoint()
    {
        var shop = await SeedShop();
        var cashier = Client(shop.CashierId, "Cashier", shop.TenantId);

        foreach (var (method, path) in Restricted())
        {
            var res = await Send(cashier, method, path);
            Assert.True(res.StatusCode == HttpStatusCode.Forbidden,
                $"{method} {path}: cashier got {(int)res.StatusCode}, expected 403");
        }
    }

    [PostgreSqlC1Fact]
    public async Task OwnerAndManager_PassAuthorization_OnEveryRestrictedFinancialEndpoint()
    {
        var shop = await SeedShop();
        var clients = new[]
        {
            ("BoutiqueOwner", Client(shop.OwnerId, "BoutiqueOwner", shop.TenantId)),
            ("StoreManager",  Client(shop.ManagerId, "StoreManager", shop.TenantId)),
        };

        foreach (var (role, client) in clients)
        foreach (var (method, path) in Restricted())
        {
            var res = await Send(client, method, path);
            Assert.True(res.StatusCode != HttpStatusCode.Forbidden && res.StatusCode != HttpStatusCode.Unauthorized,
                $"{role} {method} {path}: got {(int)res.StatusCode}, expected to pass authorization");
        }
    }

    [PostgreSqlC1Fact]
    public async Task Unauthenticated_GetsUnauthorized()
    {
        var anon = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        foreach (var (method, path) in Restricted())
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send(anon, method, path)).StatusCode);
    }

    // Sales require an Idempotency-Key header (CompleteSale_Validator), exactly as
    // the POS sends one; each call here uses a fresh key.
    private static Task<HttpResponseMessage> PostSale(HttpClient c, bool credit)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/sales") { Content = JsonContent.Create(SaleBody(credit)) };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        return c.SendAsync(req);
    }

    private static object SaleBody(bool credit) => new
    {
        items = new[] { new { productVariantId = Guid.NewGuid(), quantity = 1 } },
        payments = new[] { new { paymentMode = "Cash", amount = 1m } },
        customerId = Guid.NewGuid(),
        isCreditSale = credit,
    };

    [PostgreSqlC1Fact]
    public async Task CreditSale_ByCashier_Is403_BeforeAnythingPosts_WhileOrdinarySaleIsNotForbidden()
    {
        var shop = await SeedShop();
        var cashier = Client(shop.CashierId, "Cashier", shop.TenantId);
        var owner = Client(shop.OwnerId, "BoutiqueOwner", shop.TenantId);

        var credit = await PostSale(cashier, credit: true);
        Assert.Equal(HttpStatusCode.Forbidden, credit.StatusCode);
        Assert.Contains("credit_sale_forbidden", await credit.Content.ReadAsStringAsync());

        // Positive controls: the cashier's ordinary sale and the owner's credit sale
        // are not rejected for permission (they fail later, on the made-up variant).
        var ordinary = await PostSale(cashier, credit: false);
        Assert.NotEqual(HttpStatusCode.Forbidden, ordinary.StatusCode);
        var ownerCredit = await PostSale(owner, credit: true);
        Assert.NotEqual(HttpStatusCode.Forbidden, ownerCredit.StatusCode);
        Assert.DoesNotContain("credit_sale_forbidden", await ownerCredit.Content.ReadAsStringAsync());

        // Nothing was posted for this tenant.
        await using var db = NewDb(shop.TenantId);
        Assert.False(await db.Sales.IgnoreQueryFilters().AnyAsync(s => s.TenantId == shop.TenantId));
    }
}
