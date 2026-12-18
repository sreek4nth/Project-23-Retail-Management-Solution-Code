using BoutiquePOS.Application.Features.Auth.Login;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 8a (CTL-15/OPS-14): every login attempt for a known company is in its audit log.
public class W1_LoginEvents_Tests
{
    private sealed class PlainHasher : IPasswordHasher // test only: the "hash" is the password
    {
        public string Hash(string password) => password;
        public bool Verify(string password, string hash) => password == hash;
    }

    private sealed class FakeJwt : IJwtService
    {
        public string GenerateToken(Guid userId, string email, string role, Guid tenantId, bool isSupportAccount = false) => "token";
    }

    private sealed record World(BoutiqueDbContext Db, Guid TenantId, string Slug, User User);

    private static async Task WithWorld(Func<World, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var tenantRow = new Tenant { Name = "Login test", Slug = "w1-login-" + Guid.NewGuid().ToString("N")[..10], IsActive = true };
        var tenant = new TenantContext();
        tenant.SetTenant(tenantRow.Id, tenantRow.Slug);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var user = new User
        {
            TenantId = tenantRow.Id, Email = "asha@test.local", PasswordHash = "right-pass", FullName = "Asha",
            Role = UserRole.StoreManager, IsActive = true,
        };
        db.Tenants.Add(tenantRow);
        db.Users.Add(user);
        await db.SaveChangesAsync();

        await test(new World(db, tenantRow.Id, tenantRow.Slug, user));
    }

    private static Task<BoutiquePOS.Application.Common.Result<Auth_Login_Response>> Login(World w, string email, string password) =>
        new Auth_Login_Handler(w.Db, new FakeJwt(), new PlainHasher()).Handle(
            new Auth_Login_Query { TenantSlug = w.Slug, Email = email, Password = password, ClientIp = "203.0.113.7" }, default);

    private static Task<List<BoutiquePOS.Domain.Entities.Audit.AuditLog>> Events(World w) =>
        w.Db.AuditLogs.AsNoTracking().Where(a => a.TenantId == w.TenantId).OrderBy(a => a.OccurredAt).ToListAsync();

    [PostgreSqlC1Fact]
    public Task Successful_login_is_recorded_with_user_and_ip() => WithWorld(async w =>
    {
        Assert.True((await Login(w, "asha@test.local", "right-pass")).IsSuccess);

        var e = Assert.Single(await Events(w));
        Assert.Equal(AuditAction.UserLoggedIn, e.Action);
        Assert.Equal(w.User.Id, e.UserId);
        Assert.Equal("StoreManager", e.UserRole);
        Assert.Equal("203.0.113.7", e.IpAddress);
    });

    [PostgreSqlC1Fact]
    public Task Wrong_password_and_unknown_email_are_recorded_without_the_password() => WithWorld(async w =>
    {
        Assert.False((await Login(w, "asha@test.local", "guess-1")).IsSuccess);
        Assert.False((await Login(w, "nobody@test.local", "guess-2")).IsSuccess);

        var events = await Events(w);
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal(AuditAction.LoginFailed, e.Action));
        Assert.Contains("attempt 1 of 5", events[0].Description);
        Assert.Contains("nobody@test.local", events[1].Description);
        Assert.Equal(Guid.Empty, events[1].UserId);
        Assert.DoesNotContain(events, e => e.Description.Contains("guess"));
    });

    [PostgreSqlC1Fact]
    public Task Fifth_wrong_password_locks_and_the_next_try_is_refused() => WithWorld(async w =>
    {
        for (var i = 0; i < 5; i++) await Login(w, "asha@test.local", "wrong");
        var refused = await Login(w, "asha@test.local", "right-pass"); // locked, even with the right password

        Assert.False(refused.IsSuccess);
        var actions = (await Events(w)).Select(e => e.Action).ToList();
        Assert.Equal(5, actions.Count(a => a == AuditAction.LoginFailed));
        Assert.Single(actions, AuditAction.AccountLocked);
        Assert.Equal(AuditAction.LoginRefusedLocked, actions[^1]);
        Assert.DoesNotContain(AuditAction.UserLoggedIn, actions);
    });
}
