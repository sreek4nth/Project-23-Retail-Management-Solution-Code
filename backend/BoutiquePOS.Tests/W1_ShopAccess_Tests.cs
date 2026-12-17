using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 2b (NR-02 / ENG-07): per-shop grants resolved on the server.
// Staff are confined to active grants; revoked, expired or inactive users get nothing; owners are group-wide.

/// <summary>Test stub: group-wide scope (used where grants are not the subject of the test).</summary>
internal sealed class AllShopsScope : IShopScopeService
{
    public static readonly AllShopsScope Instance = new();
    public Task<ShopScope> GetScopeAsync(ShopCapability capability, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ShopScope(true, new HashSet<Guid>()));
    public Task<bool> HasAsync(Guid shopId, ShopCapability capability, CancellationToken cancellationToken = default) =>
        Task.FromResult(true);
}

public class W1_ShopAccess_Validation_Tests
{
    [Fact]
    public void Grant_rejects_past_expiry_and_unknown_capability()
    {
        var result = new GrantShopAccess_Validator().Validate(new GrantShopAccess_Command
        {
            UserId = Guid.NewGuid(), ShopId = Guid.NewGuid(),
            Capability = (ShopCapability)99, ExpiresAt = DateTime.UtcNow.AddMinutes(-1),
        });
        Assert.Contains(result.Errors, e => e.PropertyName == "Capability");
        Assert.Contains(result.Errors, e => e.PropertyName == "ExpiresAt");
    }

    [Fact]
    public void Grant_accepts_future_expiry()
    {
        var result = new GrantShopAccess_Validator().Validate(new GrantShopAccess_Command
        {
            UserId = Guid.NewGuid(), ShopId = Guid.NewGuid(),
            Capability = ShopCapability.Sell, ExpiresAt = DateTime.UtcNow.AddDays(1),
        });
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("BoutiqueOwner", true)]
    [InlineData("SuperAdmin", true)]
    [InlineData("StoreManager", false)]
    [InlineData("Cashier", false)]
    [InlineData(null, false)]
    public void Only_owner_and_super_admin_are_group_wide(string? role, bool groupWide)
    {
        Assert.Equal(groupWide, ShopScopeService.IsGroupWideRole(role));
    }
}

public class W1_ShopAccess_Db_Tests
{
    private sealed class TestUser : ICurrentUserContext
    {
        public Guid UserId { get; set; }
        public string Role { get; set; } = "Cashier";
    }

    private sealed class RecordingAudit : IAuditLogService
    {
        public List<AuditAction> Actions { get; } = new();
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) =>
            Actions.Add(action);
    }

    private sealed class Fixture
    {
        public required BoutiqueDbContext Db { get; init; }
        public required TenantContext Tenant { get; init; }
        public required User Owner { get; init; }
        public required User Manager { get; init; }
        public required User Cashier { get; init; }
        public required Guid ShopA { get; init; }
        public required Guid ShopB { get; init; }
        public RecordingAudit Audit { get; } = new();

        public TestUser As(User u) => new() { UserId = u.Id, Role = u.Role.ToString() };
        public ShopScopeService ScopeFor(User u) => new(Db, Tenant, As(u));
        public GrantShopAccess_Handler Granter() => new(Db, Tenant, As(Owner), Audit);
        public RevokeShopAccess_Handler Revoker() => new(Db, Tenant, As(Owner), Audit);
    }

    private static string Cs()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1",
            new NpgsqlConnectionStringBuilder(cs).Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return cs!;
    }

    private static User NewUser(Guid tenantId, UserRole role) => new()
    {
        TenantId = tenantId, Role = role, FullName = role.ToString(), PasswordHash = "x",
        Email = $"{role}-{Guid.NewGuid():N}@w1-grants.example",
    };

    private static async Task<Fixture> CreateAsync(BoutiqueDbContext db, TenantContext tenant)
    {
        var owner = NewUser(tenant.TenantId, UserRole.BoutiqueOwner);
        var manager = NewUser(tenant.TenantId, UserRole.StoreManager);
        var cashier = NewUser(tenant.TenantId, UserRole.Cashier);
        db.Users.AddRange(owner, manager, cashier);
        await db.SaveChangesAsync();

        var entity = await new CreateLegalEntity_Handler(db, tenant).Handle(new CreateLegalEntity_Command { Name = "Grants entity" }, default);
        var shops = new CreateShop_Handler(db, tenant);
        var a = await shops.Handle(new CreateShop_Command { LegalEntityId = entity.Data!.Id, Code = "A", Name = "Shop A" }, default);
        var b = await shops.Handle(new CreateShop_Command { LegalEntityId = entity.Data!.Id, Code = "B", Name = "Shop B" }, default);

        return new Fixture
        {
            Db = db, Tenant = tenant, Owner = owner, Manager = manager, Cashier = cashier,
            ShopA = a.Data!.Id, ShopB = b.Data!.Id,
        };
    }

    private static TenantContext NewTenant()
    {
        var tid = Guid.NewGuid();
        var t = new TenantContext();
        t.SetTenant(tid, "w1-grants-" + tid.ToString("N")[..8]);
        return t;
    }

    [PostgreSqlC1Fact]
    public async Task Staff_are_confined_to_granted_shops_and_capabilities()
    {
        var tenant = NewTenant();
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await CreateAsync(db, tenant);

        // No grants yet: staff see nothing, owner sees everything.
        Assert.Empty((await f.ScopeFor(f.Cashier).GetScopeAsync(ShopCapability.View)).ShopIds);
        Assert.True((await f.ScopeFor(f.Owner).GetScopeAsync(ShopCapability.View)).AllShops);

        var grant = await f.Granter().Handle(new GrantShopAccess_Command { UserId = f.Cashier.Id, ShopId = f.ShopA, Capability = ShopCapability.Sell }, default);
        Assert.True(grant.IsSuccess, grant.Error);

        var cashierScope = f.ScopeFor(f.Cashier);
        Assert.Equal(new[] { f.ShopA }, (await cashierScope.GetScopeAsync(ShopCapability.View)).ShopIds.ToArray());
        Assert.Equal(new[] { f.ShopA }, (await cashierScope.GetScopeAsync(ShopCapability.Sell)).ShopIds.ToArray());
        Assert.Empty((await cashierScope.GetScopeAsync(ShopCapability.Refund)).ShopIds);
        Assert.False(await cashierScope.HasAsync(f.ShopB, ShopCapability.View));
        Assert.True(await cashierScope.HasAsync(f.ShopA, ShopCapability.Sell));

        // Structure is filtered: the cashier sees only Shop A; the owner sees both.
        var cashierTree = await new GetOrganizationStructure_Handler(db, tenant, cashierScope).Handle(new GetOrganizationStructure_Query(), default);
        Assert.Equal(new[] { "A" }, cashierTree.Data!.Single().Shops.Select(s => s.Code).ToArray());
        var ownerTree = await new GetOrganizationStructure_Handler(db, tenant, f.ScopeFor(f.Owner)).Handle(new GetOrganizationStructure_Query(), default);
        Assert.Equal(new[] { "A", "B" }, ownerTree.Data!.Single().Shops.Select(s => s.Code).ToArray());

        // A manager without grants sees no shops and no entity.
        var managerTree = await new GetOrganizationStructure_Handler(db, tenant, f.ScopeFor(f.Manager)).Handle(new GetOrganizationStructure_Query(), default);
        Assert.Empty(managerTree.Data!);

        // My-scope lists the shop with View implied.
        var mine = await new GetMyShopScope_Handler(db, tenant, f.As(f.Cashier), cashierScope).Handle(new GetMyShopScope_Query(), default);
        var myShop = Assert.Single(mine.Data!.Shops);
        Assert.False(mine.Data!.AllShops);
        Assert.Equal(new[] { ShopCapability.View, ShopCapability.Sell }, myShop.Capabilities.ToArray());
            Assert.Equal("Grants entity", myShop.LegalEntityName);

        Assert.Equal(new[] { AuditAction.ShopAccessGranted }, f.Audit.Actions.ToArray());
    }

    [PostgreSqlC1Fact]
    public async Task Revoked_expired_and_inactive_give_no_access()
    {
        var tenant = NewTenant();
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await CreateAsync(db, tenant);

        // Revoked.
        var grant = await f.Granter().Handle(new GrantShopAccess_Command { UserId = f.Cashier.Id, ShopId = f.ShopA, Capability = ShopCapability.Sell }, default);
        var revoked = await f.Revoker().Handle(new RevokeShopAccess_Command { GrantId = grant.Data!.Id }, default);
        Assert.True(revoked.IsSuccess, revoked.Error);
        Assert.False(revoked.Data!.IsActive);
        Assert.Empty((await f.ScopeFor(f.Cashier).GetScopeAsync(ShopCapability.View)).ShopIds);
        Assert.Equal("ALREADY_REVOKED", (await f.Revoker().Handle(new RevokeShopAccess_Command { GrantId = grant.Data!.Id }, default)).Code);
        Assert.Equal(new[] { AuditAction.ShopAccessGranted, AuditAction.ShopAccessRevoked }, f.Audit.Actions.ToArray());

        // Expired (written directly: the API refuses a past expiry).
        db.UserShopGrants.Add(new UserShopGrant
        {
            TenantId = tenant.TenantId, UserId = f.Manager.Id, ShopId = f.ShopB, Capability = ShopCapability.View,
            GrantedByUserId = f.Owner.Id, ExpiresAt = DateTime.UtcNow.AddMinutes(-5),
        });
        await db.SaveChangesAsync();
        Assert.Empty((await f.ScopeFor(f.Manager).GetScopeAsync(ShopCapability.View)).ShopIds);

        // Inactive user: an active grant no longer counts.
        await f.Granter().Handle(new GrantShopAccess_Command { UserId = f.Manager.Id, ShopId = f.ShopB, Capability = ShopCapability.View }, default);
        Assert.Single((await f.ScopeFor(f.Manager).GetScopeAsync(ShopCapability.View)).ShopIds);
        f.Manager.IsActive = false;
        await db.SaveChangesAsync();
        Assert.Empty((await f.ScopeFor(f.Manager).GetScopeAsync(ShopCapability.View)).ShopIds);
    }

    [PostgreSqlC1Fact]
    public async Task Grant_rules_and_group_isolation()
    {
        var tenant = NewTenant();
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var f = await CreateAsync(db, tenant);

        // Owners are group-wide: no grants for them.
        Assert.Equal("GROUP_WIDE_ROLE", (await f.Granter().Handle(new GrantShopAccess_Command { UserId = f.Owner.Id, ShopId = f.ShopA, Capability = ShopCapability.Sell }, default)).Code);

        // Duplicate active grant.
        await f.Granter().Handle(new GrantShopAccess_Command { UserId = f.Cashier.Id, ShopId = f.ShopA, Capability = ShopCapability.Sell }, default);
        Assert.Equal("DUPLICATE", (await f.Granter().Handle(new GrantShopAccess_Command { UserId = f.Cashier.Id, ShopId = f.ShopA, Capability = ShopCapability.Sell }, default)).Code);

        // Unknown shop or a user from another group: not found, nothing created.
        Assert.Equal("NOT_FOUND", (await f.Granter().Handle(new GrantShopAccess_Command { UserId = f.Cashier.Id, ShopId = Guid.NewGuid(), Capability = ShopCapability.Sell }, default)).Code);
        var outsider = NewUser(Guid.NewGuid(), UserRole.Cashier);
        db.Users.Add(outsider);
        await db.SaveChangesAsync();
        Assert.Equal("NOT_FOUND", (await f.Granter().Handle(new GrantShopAccess_Command { UserId = outsider.Id, ShopId = f.ShopA, Capability = ShopCapability.Sell }, default)).Code);

        // The outsider's own scope in this group is empty even with a forged token for this tenant.
        Assert.Empty((await f.ScopeFor(outsider).GetScopeAsync(ShopCapability.View)).ShopIds);

        // Listing shows the one active grant.
        var list = await new ListShopGrants_Handler(db, tenant).Handle(new ListShopGrants_Query(), default);
        var only = Assert.Single(list.Data!);
        Assert.Equal(f.Cashier.Id, only.UserId);
    }
}