using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Organization;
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

// W6-C06 (W6 review; GAP-W6-006, DEC-12, F-48): staff lifecycle through the hosted API (JWT, middleware, owner policy,
// controller, handlers, PostgreSQL and the session-version trigger):
//   - the owner lists staff logins (also switched-off ones), switches a cashier off and on again and changes a
//     manager to cashier, each with a reason, audited;
//   - the old token stops working at once and switching on again does not bring it back; a new sign-in works;
//   - shop grants and the login itself stay (nothing deleted);
//   - refused: a manager, the owner's own login, another owner, a role outside manager / cashier, no reason,
//     a login of another group.
// Synthetic users in fresh tenants of boutiquepos_c1.
public class W6_C06_StaffLifecycle_HttpTests : IClassFixture<SecurityApiFactory>
{
    private readonly SecurityApiFactory _factory;
    public W6_C06_StaffLifecycle_HttpTests(SecurityApiFactory factory) => _factory = factory;

    private const string Password = "Synthetic#W6c06";

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        var t = new TenantContext();
        t.SetTenant(tenantId, "w6c06");
        return new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, t);
    }

    private sealed record Group(Guid TenantId, string Slug, Guid OwnerId, Guid OtherOwnerId, Guid ManagerId, Guid CashierId, string CashierEmail, Guid ShopId);

    private static async Task<Group> Seed()
    {
        var tenantId = Guid.NewGuid();
        var slug = "w6c06-" + tenantId.ToString("N")[..10];
        await using var db = NewDb(tenantId);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "W6-C06 " + slug, Slug = slug, IsActive = true });
        var hash = new PasswordHasher().Hash(Password);
        User U(UserRole role, string prefix) => new()
        {
            TenantId = tenantId, Email = $"{prefix}-{Guid.NewGuid():N}@w6c06.example", PasswordHash = hash,
            FullName = $"{prefix} {slug}", Role = role, IsActive = true,
        };
        var owner = U(UserRole.BoutiqueOwner, "owner");
        var otherOwner = U(UserRole.BoutiqueOwner, "owner2");
        var manager = U(UserRole.StoreManager, "manager");
        var cashier = U(UserRole.Cashier, "cashier");
        db.Users.AddRange(owner, otherOwner, manager, cashier);
        var entity = new LegalEntity { TenantId = tenantId, Name = "Synthetic Entity " + slug };
        var shop = new Shop { TenantId = tenantId, LegalEntityId = entity.Id, Code = "S1", Name = "Synthetic shop" };
        db.LegalEntities.Add(entity);
        db.Shops.Add(shop);
        db.UserShopGrants.Add(new UserShopGrant { TenantId = tenantId, UserId = cashier.Id, ShopId = shop.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.Id });
        await db.SaveChangesAsync();
        return new Group(tenantId, slug, owner.Id, otherOwner.Id, manager.Id, cashier.Id, cashier.Email, shop.Id);
    }

    private string Token(Guid userId, string role, Guid tenantId, int sessionVersion)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtService>()
            .GenerateToken(userId, $"{userId:N}@w6c06.example", role, tenantId, false, sessionVersion);
    }

    private HttpClient Client(string? bearer = null)
    {
        var c = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (bearer is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return c;
    }

    private static StringContent Json(string body) => new(body, System.Text.Encoding.UTF8, "application/json");

    private static async Task<User> UserOf(Guid tenantId, Guid userId)
    {
        await using var db = NewDb(tenantId);
        return await db.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == userId);
    }

    [PostgreSqlC1Fact]
    public async Task The_owner_switches_a_cashier_off_and_on_and_the_old_session_never_comes_back()
    {
        var g = await Seed();
        var owner = Client(Token(g.OwnerId, "BoutiqueOwner", g.TenantId, 0));
        var cashierOld = Token(g.CashierId, "Cashier", g.TenantId, 0);
        Assert.Equal(HttpStatusCode.OK, (await Client(cashierOld).GetAsync("/api/hsn")).StatusCode);

        var list = await owner.GetFromJsonAsync<JsonElement>("/api/organization/staff/accounts");
        Assert.Equal(2, list.GetArrayLength());   // the manager and the cashier; owners are not listed

        var off = await owner.PostAsync($"/api/organization/staff/{g.CashierId}/active", Json("{\"isActive\":false,\"reason\":\"Synthetic: left the job\"}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.False((await UserOf(g.TenantId, g.CashierId)).IsActive);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(cashierOld).GetAsync("/api/hsn")).StatusCode);   // at once

        var login = await Client().PostAsJsonAsync("/api/auth/login", new { tenantSlug = g.Slug, email = g.CashierEmail, password = Password });
        Assert.NotEqual(HttpStatusCode.OK, login.StatusCode);   // a switched-off login cannot sign in

        // The switched-off login is still listed, so the owner can switch it on again.
        var listed = await owner.GetFromJsonAsync<JsonElement>("/api/organization/staff/accounts");
        Assert.Contains(listed.EnumerateArray(), e => e.GetProperty("id").GetGuid() == g.CashierId && !e.GetProperty("isActive").GetBoolean());

        var on = await owner.PostAsync($"/api/organization/staff/{g.CashierId}/active", Json("{\"isActive\":true,\"reason\":\"Synthetic: back at work\"}"));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(cashierOld).GetAsync("/api/hsn")).StatusCode);   // not revived

        var fresh = await Client().PostAsJsonAsync("/api/auth/login", new { tenantSlug = g.Slug, email = g.CashierEmail, password = Password });
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        var token = (await fresh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await Client(token).GetAsync("/api/hsn")).StatusCode);

        // The same request again changes nothing (no extra audit row, no extra session change).
        var versionBefore = (await UserOf(g.TenantId, g.CashierId)).SessionVersion;
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/organization/staff/{g.CashierId}/active", Json("{\"isActive\":true,\"reason\":\"Synthetic: again\"}"))).StatusCode);
        Assert.Equal(versionBefore, (await UserOf(g.TenantId, g.CashierId)).SessionVersion);

        await using var db = NewDb(g.TenantId);
        Assert.Equal(2, await db.AuditLogs.IgnoreQueryFilters().CountAsync(a => a.TenantId == g.TenantId && a.Action == AuditAction.StaffChanged && a.EntityId == g.CashierId));
        Assert.Equal(1, await db.UserShopGrants.IgnoreQueryFilters().CountAsync(x => x.UserId == g.CashierId && x.RevokedAt == null));   // grant kept
        Assert.True(await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == g.CashierId));                                           // nothing deleted
    }

    [PostgreSqlC1Fact]
    public async Task The_owner_changes_a_manager_to_cashier_and_the_old_manager_session_ends()
    {
        var g = await Seed();
        var owner = Client(Token(g.OwnerId, "BoutiqueOwner", g.TenantId, 0));
        var managerOld = Token(g.ManagerId, "StoreManager", g.TenantId, 0);
        Assert.Equal(HttpStatusCode.OK, (await Client(managerOld).GetAsync("/api/suppliers")).StatusCode);

        var changed = await owner.PostAsync($"/api/organization/staff/{g.ManagerId}/role", Json("{\"role\":\"Cashier\",\"reason\":\"Synthetic: works the counter now\"}"));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(UserRole.Cashier, (await UserOf(g.TenantId, g.ManagerId)).Role);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(managerOld).GetAsync("/api/suppliers")).StatusCode);

        await using var db = NewDb(g.TenantId);
        var audit = await db.AuditLogs.IgnoreQueryFilters().SingleAsync(a => a.TenantId == g.TenantId && a.Action == AuditAction.StaffChanged && a.EntityId == g.ManagerId);
        Assert.Contains("StoreManager -> Cashier", audit.Description);
    }

    [PostgreSqlC1Fact]
    public async Task Staff_changes_are_refused_outside_the_owners_bounded_rights()
    {
        var g = await Seed();
        var other = await Seed();
        var owner = Client(Token(g.OwnerId, "BoutiqueOwner", g.TenantId, 0));
        var manager = Client(Token(g.ManagerId, "StoreManager", g.TenantId, 0));
        const string offBody = "{\"isActive\":false,\"reason\":\"Synthetic\"}";

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/organization/staff/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync($"/api/organization/staff/{g.CashierId}/active", Json(offBody))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync($"/api/organization/staff/{g.OwnerId}/active", Json(offBody))).StatusCode);        // own login
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync($"/api/organization/staff/{g.OtherOwnerId}/active", Json(offBody))).StatusCode);   // another owner
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync($"/api/organization/staff/{other.CashierId}/active", Json(offBody))).StatusCode);   // other group
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync($"/api/organization/staff/{Guid.NewGuid()}/active", Json(offBody))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync($"/api/organization/staff/{g.CashierId}/role", Json("{\"role\":\"BoutiqueOwner\",\"reason\":\"Synthetic\"}"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync($"/api/organization/staff/{g.CashierId}/active", Json("{\"isActive\":false,\"reason\":\"\"}"))).StatusCode);

        // Nothing changed.
        Assert.True((await UserOf(g.TenantId, g.CashierId)).IsActive);
        Assert.Equal(UserRole.Cashier, (await UserOf(g.TenantId, g.CashierId)).Role);
        Assert.True((await UserOf(g.TenantId, g.OtherOwnerId)).IsActive);
        Assert.True((await UserOf(other.TenantId, other.CashierId)).IsActive);
    }
}
