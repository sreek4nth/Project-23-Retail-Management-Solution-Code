// W6-0a: cross-track findings checked through the hosted API (JWT bearer, TenantResolverMiddleware, role policies,
// controllers, PostgreSQL), because handler tests bypass the pipeline that enforces them.
//   GAP-W6-001 (F-79): a cashier calling the server directly is refused for HSN create, item tax mapping, supplier
//                      list / details / purchase history and the credit-limit sweep; reads a cashier needs stay open.
//   GAP-W6-002 (F-48): a token works only while its user is active, has the token's role and the token's session
//                      version is current. Switching off, switching on again, a role change or a new password ends
//                      every older token at the next request; a fresh login gets the new version.
// Synthetic users in fresh tenants of boutiquepos_c1; tokens minted with the app's IJwtService (test key).

using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BoutiquePOS.Domain.Entities;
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

public class W6_0a_Security_HttpTests : IClassFixture<SecurityApiFactory>
{
    private readonly SecurityApiFactory _factory;
    public W6_0a_Security_HttpTests(SecurityApiFactory factory) => _factory = factory;

    private const string Password = "Synthetic#W6a";

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        var t = new TenantContext();
        t.SetTenant(tenantId, "w6a");
        return new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, t);
    }

    private sealed record Shop(Guid TenantId, string Slug, Guid CashierId, string CashierEmail, Guid ManagerId, Guid OwnerId);

    private static async Task<Shop> SeedShop()
    {
        var tenantId = Guid.NewGuid();
        var slug = "w6a-" + tenantId.ToString("N")[..10];
        await using var db = NewDb(tenantId);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "W6-0a " + slug, Slug = slug, IsActive = true });
        var hash = new PasswordHasher().Hash(Password);
        User U(UserRole role, string prefix) => new()
        {
            TenantId = tenantId, Email = $"{prefix}-{Guid.NewGuid():N}@w6a.example", PasswordHash = hash,
            FullName = $"{prefix} {slug}", Role = role, IsActive = true,
        };
        var cashier = U(UserRole.Cashier, "cashier");
        var manager = U(UserRole.StoreManager, "manager");
        var owner = U(UserRole.BoutiqueOwner, "owner");
        db.Users.AddRange(cashier, manager, owner);
        await db.SaveChangesAsync();
        return new Shop(tenantId, slug, cashier.Id, cashier.Email, manager.Id, owner.Id);
    }

    private string Token(Guid userId, string role, Guid tenantId, int? sessionVersion = null)
    {
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtService>();
        return sessionVersion is int v
            ? jwt.GenerateToken(userId, $"{userId:N}@w6a.example", role, tenantId, false, v)
            : jwt.GenerateToken(userId, $"{userId:N}@w6a.example", role, tenantId);
    }

    private HttpClient Client(string? bearer = null)
    {
        var c = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (bearer is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return c;
    }

    private static StringContent Json(string body = "{}") => new(body, System.Text.Encoding.UTF8, "application/json");

    private static async Task UpdateUser(Guid tenantId, Guid userId, Action<User> change)
    {
        await using var db = NewDb(tenantId);
        var user = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == userId);
        change(user);
        await db.SaveChangesAsync();
    }

    private static async Task<int> VersionOf(Guid tenantId, Guid userId)
    {
        await using var db = NewDb(tenantId);
        return await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.Id == userId).Select(u => u.SessionVersion).SingleAsync();
    }

    // -- GAP-W6-001 (F-79) ------------------------------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task A_cashier_calling_the_server_directly_is_refused_for_manager_functions()
    {
        var shop = await SeedShop();
        var cashier = Client(Token(shop.CashierId, "Cashier", shop.TenantId));
        var someId = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync("/api/hsn", Json())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync("/api/hsn/map-variant", Json())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/suppliers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync($"/api/suppliers/{someId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync($"/api/suppliers/{someId}/purchase-history")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync("/api/credit-limits/sweep-expired", Json())).StatusCode);

        // Reading the HSN list (used on item screens) stays open to a cashier.
        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync("/api/hsn")).StatusCode);
    }

    [PostgreSqlC1Fact]
    public async Task A_manager_and_the_owner_keep_these_functions()
    {
        var shop = await SeedShop();
        var manager = Client(Token(shop.ManagerId, "StoreManager", shop.TenantId));
        var owner = Client(Token(shop.OwnerId, "BoutiqueOwner", shop.TenantId));

        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/suppliers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/suppliers")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/suppliers/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/credit-limits/sweep-expired", Json())).StatusCode);

        var code = "9" + Random.Shared.Next(1000000, 9999999).ToString();
        var created = await manager.PostAsync("/api/hsn",
            Json($"{{\"hsnCode\":\"{code}\",\"description\":\"Synthetic W6-0a\",\"gstRatePercent\":18}}"));
        Assert.NotEqual(HttpStatusCode.Forbidden, created.StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, created.StatusCode);
    }

    // -- GAP-W6-002 (F-48) ------------------------------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task Switching_a_user_off_ends_the_session_and_switching_on_does_not_bring_it_back()
    {
        var shop = await SeedShop();
        var oldToken = Token(shop.CashierId, "Cashier", shop.TenantId, await VersionOf(shop.TenantId, shop.CashierId));
        Assert.Equal(HttpStatusCode.OK, (await Client(oldToken).GetAsync("/api/hsn")).StatusCode);

        await UpdateUser(shop.TenantId, shop.CashierId, u => u.IsActive = false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(oldToken).GetAsync("/api/hsn")).StatusCode);

        await UpdateUser(shop.TenantId, shop.CashierId, u => u.IsActive = true);
        Assert.Equal(2, await VersionOf(shop.TenantId, shop.CashierId));   // raised by the database at each change
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(oldToken).GetAsync("/api/hsn")).StatusCode);

        // A new sign-in works and its token carries the new version.
        var login = await Client().PostAsJsonAsync("/api/auth/login",
            new { tenantSlug = shop.Slug, email = shop.CashierEmail, password = Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await login.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var fresh = body.GetProperty("token").GetString()!;
        var sv = new JwtSecurityTokenHandler().ReadJwtToken(fresh).Claims.Single(c => c.Type == JwtService.SessionVersionClaim).Value;
        Assert.Equal("2", sv);
        Assert.Equal(HttpStatusCode.OK, (await Client(fresh).GetAsync("/api/hsn")).StatusCode);
    }

    [PostgreSqlC1Fact]
    public async Task A_role_change_or_a_new_password_ends_older_sessions()
    {
        var shop = await SeedShop();
        var managerToken = Token(shop.ManagerId, "StoreManager", shop.TenantId, 0);
        Assert.Equal(HttpStatusCode.OK, (await Client(managerToken).GetAsync("/api/suppliers")).StatusCode);

        await UpdateUser(shop.TenantId, shop.ManagerId, u => u.Role = UserRole.Cashier);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(managerToken).GetAsync("/api/suppliers")).StatusCode);

        var ownerToken = Token(shop.OwnerId, "BoutiqueOwner", shop.TenantId, 0);
        Assert.Equal(HttpStatusCode.OK, (await Client(ownerToken).GetAsync("/api/hsn")).StatusCode);
        await UpdateUser(shop.TenantId, shop.OwnerId, u => u.PasswordHash = new PasswordHasher().Hash("Another#W6a"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(ownerToken).GetAsync("/api/hsn")).StatusCode);
    }

    [PostgreSqlC1Fact]
    public async Task Other_user_updates_do_not_end_sessions_and_unknown_users_are_refused()
    {
        var shop = await SeedShop();
        var token = Token(shop.CashierId, "Cashier", shop.TenantId, 0);

        // A failed-login count or a name change is not a session change.
        await UpdateUser(shop.TenantId, shop.CashierId, u => { u.FailedLoginCount = 2; u.FullName = "Renamed"; });
        Assert.Equal(0, await VersionOf(shop.TenantId, shop.CashierId));
        Assert.Equal(HttpStatusCode.OK, (await Client(token).GetAsync("/api/hsn")).StatusCode);

        // A token for a user who is not in this business, or with another role than the user has, is refused.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Client(Token(Guid.NewGuid(), "Cashier", shop.TenantId, 0)).GetAsync("/api/hsn")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Client(Token(shop.CashierId, "BoutiqueOwner", shop.TenantId, 0)).GetAsync("/api/hsn")).StatusCode);
    }
}
