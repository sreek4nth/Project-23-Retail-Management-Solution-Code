using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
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

// W7-0 (W7-03, G-03): the running build's source revision is shown to a signed-in user and to nobody else.
// Synthetic user in a fresh tenant of boutiquepos_c1.
public class W7_0_BuildIdentity_HttpTests : IClassFixture<SecurityApiFactory>
{
    private readonly SecurityApiFactory _factory;
    public W7_0_BuildIdentity_HttpTests(SecurityApiFactory factory) => _factory = factory;

    [PostgreSqlC1Fact]
    public async Task A_signed_in_user_sees_the_build_revision_and_an_anonymous_caller_does_not()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database, StringComparison.OrdinalIgnoreCase));
        var tenantId = Guid.NewGuid();
        var slug = "w70-" + tenantId.ToString("N")[..10];
        var t = new TenantContext();
        t.SetTenant(tenantId, slug);
        await using (var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, t))
        {
            db.Tenants.Add(new Tenant { Id = tenantId, Name = "W7-0 " + slug, Slug = slug, IsActive = true });
            db.Users.Add(new User
            {
                TenantId = tenantId, Email = $"cashier-{Guid.NewGuid():N}@w70.example", PasswordHash = new PasswordHasher().Hash("Synthetic#W70"),
                FullName = "Cashier " + slug, Role = UserRole.Cashier, IsActive = true,
            });
            await db.SaveChangesAsync();
        }
        Guid userId;
        await using (var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, t))
            userId = await db.Users.IgnoreQueryFilters().Where(u => u.TenantId == tenantId).Select(u => u.Id).SingleAsync();

        var anonymous = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/system/build")).StatusCode);
        var live = await anonymous.GetStringAsync("/health/live");
        Assert.DoesNotContain("revision", live, StringComparison.OrdinalIgnoreCase);

        string token;
        using (var scope = _factory.Services.CreateScope())
            token = scope.ServiceProvider.GetRequiredService<IJwtService>().GenerateToken(userId, $"{userId:N}@w70.example", "Cashier", tenantId, false, 0);
        var signedIn = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        signedIn.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await signedIn.GetAsync("/api/system/build");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        var revision = body.GetProperty("revision").GetString()!;
        Assert.Equal(BoutiquePOS.API.BuildInfo.Revision, revision);
        Assert.True(revision == "unknown" || (revision.Length >= 7 && revision.All(Uri.IsHexDigit)), revision);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("environment").GetString()));
    }
}
