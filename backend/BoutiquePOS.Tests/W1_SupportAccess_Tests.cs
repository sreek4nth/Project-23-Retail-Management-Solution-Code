using BoutiquePOS.Application.Features.Auth.Login;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 8b (ADM-20/OPS-21/OPS-22): a support account works only during an Owner-given grant.
public class W1_SupportAccess_Tests
{
    private sealed class PlainHasher : IPasswordHasher
    {
        public string Hash(string password) => password;
        public bool Verify(string password, string hash) => password == hash;
    }

    private sealed class RecordingJwt : IJwtService
    {
        public bool? LastSupportFlag;
        public string GenerateToken(Guid userId, string email, string role, Guid tenantId, bool isSupportAccount = false)
        {
            LastSupportFlag = isSupportAccount;
            return "token";
        }
    }

    private sealed class OwnerContext : ICurrentUserContext
    {
        public Guid UserId { get; init; }
        public string Role => "BoutiqueOwner";
    }

    private sealed record World(BoutiqueDbContext Db, TenantContext Tenant, string Slug, User Owner, User Helper, User Cashier);

    private static async Task WithWorld(Func<World, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var tenantRow = new Tenant { Name = "Support test", Slug = "w1-supp-" + Guid.NewGuid().ToString("N")[..10], IsActive = true };
        var tenant = new TenantContext();
        tenant.SetTenant(tenantRow.Id, tenantRow.Slug);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        User NewUser(string email, UserRole role) => new()
        {
            TenantId = tenantRow.Id, Email = email, PasswordHash = "pass", FullName = email, Role = role, IsActive = true,
        };
        var owner = NewUser("owner@test.local", UserRole.BoutiqueOwner);
        var helper = NewUser("vendor@test.local", UserRole.StoreManager);
        var cashier = NewUser("cash@test.local", UserRole.Cashier);
        db.Tenants.Add(tenantRow);
        db.Users.AddRange(owner, helper, cashier);
        await db.SaveChangesAsync();
        await test(new World(db, tenant, tenantRow.Slug, owner, helper, cashier));
    }

    private static OwnerContext Owner(World w) => new() { UserId = w.Owner.Id };

    private static Task<BoutiquePOS.Application.Common.Result<bool>> Mark(World w, Guid userId, bool on) =>
        new SupportAccount_Set_Handler(w.Db, w.Tenant, Owner(w)).Handle(new SupportAccount_Set_Command { UserId = userId, IsSupportAccount = on }, default);

    private static Task<BoutiquePOS.Application.Common.Result<SupportGrantDto>> Open(World w, Guid userId, int hours = 4, string reason = "Fix printer setup") =>
        new SupportGrant_Open_Handler(w.Db, w.Tenant, Owner(w)).Handle(new SupportGrant_Open_Command { UserId = userId, Hours = hours, Reason = reason }, default);

    private static async Task<(bool Ok, bool? SupportFlag)> Login(World w, string email)
    {
        var jwt = new RecordingJwt();
        var r = await new Auth_Login_Handler(w.Db, jwt, new PlainHasher())
            .Handle(new Auth_Login_Query { TenantSlug = w.Slug, Email = email, Password = "pass" }, default);
        return (r.IsSuccess, jwt.LastSupportFlag);
    }

    [Fact]
    public void Grant_needs_a_reason_and_1_to_72_hours()
    {
        var v = new SupportGrant_Open_Validator();
        Assert.True(v.Validate(new SupportGrant_Open_Command { UserId = Guid.NewGuid(), Hours = 72, Reason = "Fix printer" }).IsValid);
        Assert.False(v.Validate(new SupportGrant_Open_Command { UserId = Guid.NewGuid(), Hours = 73, Reason = "Fix printer" }).IsValid);
        Assert.False(v.Validate(new SupportGrant_Open_Command { UserId = Guid.NewGuid(), Hours = 0, Reason = "Fix printer" }).IsValid);
        Assert.False(v.Validate(new SupportGrant_Open_Command { UserId = Guid.NewGuid(), Hours = 4, Reason = " " }).IsValid);
    }

    [PostgreSqlC1Fact]
    public Task Normal_staff_log_in_as_before_with_no_support_flag() => WithWorld(async w =>
    {
        var (ok, flag) = await Login(w, "cash@test.local");
        Assert.True(ok);
        Assert.False(flag);
    });

    [PostgreSqlC1Fact]
    public Task Support_account_logs_in_only_while_a_grant_is_open() => WithWorld(async w =>
    {
        Assert.True((await Mark(w, w.Helper.Id, true)).IsSuccess);
        Assert.False((await Login(w, "vendor@test.local")).Ok);       // no grant yet

        var grant = (await Open(w, w.Helper.Id)).Data!;
        var (ok, flag) = await Login(w, "vendor@test.local");
        Assert.True(ok);
        Assert.True(flag);                                              // token carries the support claim
        Assert.True(await SupportAccessRules.HasOpenGrantAsync(w.Db, w.Tenant.TenantId, w.Helper.Id, DateTime.UtcNow, default));

        Assert.True((await new SupportGrant_Stop_Handler(w.Db, w.Tenant, Owner(w))
            .Handle(new SupportGrant_Stop_Command { GrantId = grant.Id }, default)).IsSuccess);
        Assert.False(await SupportAccessRules.HasOpenGrantAsync(w.Db, w.Tenant.TenantId, w.Helper.Id, DateTime.UtcNow, default));
        Assert.False((await Login(w, "vendor@test.local")).Ok);       // stopped
    });

    [PostgreSqlC1Fact]
    public Task Grant_ends_by_itself_at_its_end_time() => WithWorld(async w =>
    {
        await Mark(w, w.Helper.Id, true);
        await Open(w, w.Helper.Id, hours: 2);
        Assert.True(await SupportAccessRules.HasOpenGrantAsync(w.Db, w.Tenant.TenantId, w.Helper.Id, DateTime.UtcNow.AddHours(1), default));
        Assert.False(await SupportAccessRules.HasOpenGrantAsync(w.Db, w.Tenant.TenantId, w.Helper.Id, DateTime.UtcNow.AddHours(3), default));
    });

    [PostgreSqlC1Fact]
    public Task Rules_for_marking_and_granting() => WithWorld(async w =>
    {
        Assert.Equal("SELF", (await Mark(w, w.Owner.Id, true)).Code);
        Assert.Equal("NOT_SUPPORT_ACCOUNT", (await Open(w, w.Cashier.Id)).Code); // not marked
        await Mark(w, w.Helper.Id, true);
        Assert.True((await Open(w, w.Helper.Id)).IsSuccess);
        Assert.Equal("ALREADY_OPEN", (await Open(w, w.Helper.Id)).Code);
    });

    [PostgreSqlC1Fact]
    public Task Every_step_is_in_the_audit_log() => WithWorld(async w =>
    {
        await Mark(w, w.Helper.Id, true);
        await Login(w, "vendor@test.local");                            // refused
        var grant = (await Open(w, w.Helper.Id)).Data!;
        await new SupportGrant_Stop_Handler(w.Db, w.Tenant, Owner(w)).Handle(new SupportGrant_Stop_Command { GrantId = grant.Id }, default);

        var actions = await w.Db.AuditLogs.AsNoTracking().Where(a => a.TenantId == w.Tenant.TenantId)
            .Select(a => a.Action).ToListAsync();
        Assert.Contains(AuditAction.SupportAccountChanged, actions);
        Assert.Contains(AuditAction.SupportAccessRefused, actions);
        Assert.Contains(AuditAction.SupportAccessGranted, actions);
        Assert.Contains(AuditAction.SupportAccessRevoked, actions);
    });

    [PostgreSqlC1Fact]
    public Task Owner_page_lists_accounts_and_grants() => WithWorld(async w =>
    {
        await Mark(w, w.Helper.Id, true);
        await Open(w, w.Helper.Id);
        var data = (await new SupportAccess_Get_Handler(w.Db, w.Tenant).Handle(new SupportAccess_Get_Query(), default)).Data!;
        var helper = data.Accounts.Single(a => a.UserId == w.Helper.Id);
        Assert.True(helper.IsSupportAccount);
        Assert.NotNull(helper.OpenUntil);
        Assert.Equal("Open", Assert.Single(data.Grants).Status);
    });
}
