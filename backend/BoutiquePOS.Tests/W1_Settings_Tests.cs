using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 3 (NR-22 / ENG-01..09, W1-05): versioned settings with inheritance, validation,
// scope checks and redacted before/after audit.

public class W1_Settings_Validation_Tests
{
    private static SettingDefinition Def(string key) => SettingRegistry.Default.Find(key)!;

    [Theory]
    [InlineData("ui.page_size", "50", "50", null)]
    [InlineData("ui.page_size", " 9 ", null, "at least 10")]
    [InlineData("ui.page_size", "201", null, "at most 200")]
    [InlineData("ui.page_size", "abc", null, "whole number")]
    [InlineData("ui.theme", "DARK", "dark", null)]
    [InlineData("ui.theme", "blue", null, "one of")]
    public void Values_are_validated_and_normalised(string key, string raw, string? expected, string? errorPart)
    {
        var (value, error) = Def(key).Normalize(raw);
        Assert.Equal(expected, value);
        if (errorPart is null) Assert.Null(error);
        else Assert.Contains(errorPart, error);
    }

    [Fact]
    public void Text_length_is_limited()
    {
        Assert.NotNull(Def("receipt.footer_text").Normalize(new string('x', 201)).Error);
        Assert.Equal("Thank you", Def("receipt.footer_text").Normalize("  Thank you ").Value);
    }

    [Fact]
    public void Group_level_needs_empty_scope_and_other_levels_need_a_scope()
    {
        var v = new SetSetting_Validator();
        Assert.False(v.Validate(new SetSetting_Command { Key = "ui.theme", Level = ConfigLevel.Group, ScopeId = Guid.NewGuid() }).IsValid);
        Assert.False(v.Validate(new SetSetting_Command { Key = "ui.theme", Level = ConfigLevel.Shop, ScopeId = Guid.Empty }).IsValid);
        Assert.True(v.Validate(new SetSetting_Command { Key = "ui.theme", Level = ConfigLevel.Group, ScopeId = Guid.Empty }).IsValid);
    }
}

public class W1_Settings_Db_Tests
{
    private sealed class TestUser : ICurrentUserContext
    {
        public Guid UserId { get; set; }
        public string Role { get; set; } = "BoutiqueOwner";
    }

    private sealed class RecordingAudit : IAuditLogService
    {
        public List<string> Descriptions { get; } = new();
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default)
        {
            Descriptions.Add(description);
            return Task.CompletedTask;
        }
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null)
        {
            Assert.Equal(AuditAction.ConfigurationChanged, action);
            Descriptions.Add(description);
        }
    }

    private sealed record World(BoutiqueDbContext Db, TenantContext Tenant, User Owner, User Cashier,
        Guid ShopA, Guid ShopB, Guid CounterA1, Guid CounterB1, RecordingAudit Audit);

    private static string Cs()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1",
            new NpgsqlConnectionStringBuilder(cs).Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return cs!;
    }

    private static async Task<World> CreateAsync(BoutiqueDbContext db, TenantContext tenant)
    {
        User NewUser(UserRole role) => new()
        {
            TenantId = tenant.TenantId, Role = role, FullName = role.ToString(), PasswordHash = "x",
            Email = $"{role}-{Guid.NewGuid():N}@w1-settings.example",
        };
        var owner = NewUser(UserRole.BoutiqueOwner);
        var cashier = NewUser(UserRole.Cashier);
        db.Users.AddRange(owner, cashier);
        await db.SaveChangesAsync();

        var entity = await new CreateLegalEntity_Handler(db, tenant).Handle(new CreateLegalEntity_Command { Name = "Settings entity" }, default);
        var shops = new CreateShop_Handler(db, tenant);
        var a = await shops.Handle(new CreateShop_Command { LegalEntityId = entity.Data!.Id, Code = "A", Name = "Shop A" }, default);
        var b = await shops.Handle(new CreateShop_Command { LegalEntityId = entity.Data!.Id, Code = "B", Name = "Shop B" }, default);
        var loc = new CreateShopLocation_Handler(db, tenant);
        var a1 = await loc.Handle(new CreateShopLocation_Command { Kind = ShopLocationKind.Counter, ShopId = a.Data!.Id, Code = "C1", Name = "A counter 1" }, default);
        var b1 = await loc.Handle(new CreateShopLocation_Command { Kind = ShopLocationKind.Counter, ShopId = b.Data!.Id, Code = "C1", Name = "B counter 1" }, default);

        return new World(db, tenant, owner, cashier, a.Data!.Id, b.Data!.Id, a1.Data!.Id, b1.Data!.Id, new RecordingAudit());
    }

    private static TenantContext NewTenant()
    {
        var tid = Guid.NewGuid();
        var t = new TenantContext();
        t.SetTenant(tid, "w1-settings-" + tid.ToString("N")[..8]);
        return t;
    }

    private static TestUser As(User u) => new() { UserId = u.Id, Role = u.Role.ToString() };

    private static SetSetting_Handler Setter(World w, ISettingRegistry? registry = null) =>
        new(w.Db, w.Tenant, As(w.Owner), w.Audit, registry ?? SettingRegistry.Default);

    private static async Task<EffectiveSetting> Effective(World w, User asUser, string key, Guid? shop = null, Guid? counter = null,
        IShopScopeService? scope = null, ISettingRegistry? registry = null)
    {
        var result = await new GetEffectiveSettings_Handler(w.Db, w.Tenant, As(asUser), scope ?? AllShopsScope.Instance, registry ?? SettingRegistry.Default)
            .Handle(new GetEffectiveSettings_Query { ShopId = shop, CounterId = counter }, default);
        Assert.True(result.IsSuccess, result.Error);
        return result.Data!.Single(s => s.Key == key);
    }

    [PostgreSqlC1Fact]
    public async Task Most_specific_level_wins_and_the_source_is_shown()
    {
        var tenant = NewTenant();
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var w = await CreateAsync(db, tenant);

        var platform = await Effective(w, w.Cashier, "ui.page_size");
        Assert.Equal(("25", "Platform"), (platform.Value, platform.Source));

        Assert.True((await Setter(w).Handle(new SetSetting_Command { Key = "ui.page_size", Level = ConfigLevel.Group, Value = "50" }, default)).IsSuccess);
        Assert.True((await Setter(w).Handle(new SetSetting_Command { Key = "ui.page_size", Level = ConfigLevel.Shop, ScopeId = w.ShopA, Value = "40" }, default)).IsSuccess);
        Assert.True((await Setter(w).Handle(new SetSetting_Command { Key = "ui.page_size", Level = ConfigLevel.Counter, ScopeId = w.CounterA1, Value = "30" }, default)).IsSuccess);

        var group = await Effective(w, w.Cashier, "ui.page_size");
        Assert.Equal(("50", "Group"), (group.Value, group.Source));
        var shopB = await Effective(w, w.Cashier, "ui.page_size", w.ShopB, w.CounterB1);
        Assert.Equal(("50", "Group"), (shopB.Value, shopB.Source));
        var shopA = await Effective(w, w.Cashier, "ui.page_size", w.ShopA);
        Assert.Equal(("40", "Shop"), (shopA.Value, shopA.Source));
        var counter = await Effective(w, w.Cashier, "ui.page_size", w.ShopA, w.CounterA1);
        Assert.Equal(("30", "Counter"), (counter.Value, counter.Source));

        Assert.True((await Setter(w).Handle(new SetSetting_Command { Key = "ui.page_size", Level = ConfigLevel.User, ScopeId = w.Cashier.Id, Value = "20" }, default)).IsSuccess);
        var user = await Effective(w, w.Cashier, "ui.page_size", w.ShopA, w.CounterA1);
        Assert.Equal(("20", "User"), (user.Value, user.Source));
        // Another user's preference does not leak to the owner.
        var owner = await Effective(w, w.Owner, "ui.page_size", w.ShopA, w.CounterA1);
        Assert.Equal(("30", "Counter"), (owner.Value, owner.Source));

        // A key that does not allow User level is rejected there.
        var notAllowed = await Setter(w).Handle(new SetSetting_Command { Key = "receipt.footer_text", Level = ConfigLevel.User, ScopeId = w.Cashier.Id, Value = "x" }, default);
        Assert.Equal("LEVEL_NOT_ALLOWED", notAllowed.Code);
    }

    [PostgreSqlC1Fact]
    public async Task Changes_are_versioned_audited_and_can_be_cleared()
    {
        var tenant = NewTenant();
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var w = await CreateAsync(db, tenant);

        var v1 = await Setter(w).Handle(new SetSetting_Command { Key = "ui.theme", Level = ConfigLevel.Group, Value = "light" }, default);
        var v2 = await Setter(w).Handle(new SetSetting_Command { Key = "ui.theme", Level = ConfigLevel.Group, Value = "Dark" }, default);
        var same = await Setter(w).Handle(new SetSetting_Command { Key = "ui.theme", Level = ConfigLevel.Group, Value = "dark" }, default);
        Assert.Equal((1, 2, 2), (v1.Data!.Version, v2.Data!.Version, same.Data!.Version));
        Assert.Equal("dark", v2.Data!.Value);

        var cleared = await Setter(w).Handle(new SetSetting_Command { Key = "ui.theme", Level = ConfigLevel.Group, Value = null }, default);
        Assert.Equal(3, cleared.Data!.Version);
        Assert.False(cleared.Data!.IsCurrent);
        var back = await Effective(w, w.Owner, "ui.theme");
        Assert.Equal(("system", "Platform"), (back.Value, back.Source));
        Assert.Equal("NOTHING_TO_CLEAR", (await Setter(w).Handle(new SetSetting_Command { Key = "ui.theme", Level = ConfigLevel.Group, Value = null }, default)).Code);

        // History is kept: 3 versions, none deleted, at most one current.
        var history = await db.ConfigurationValues.Where(v => v.TenantId == tenant.TenantId && v.Key == "ui.theme").OrderBy(v => v.Version).ToListAsync();
        Assert.Equal(new int[] { 1, 2, 3 }, history.Select(h => h.Version).ToArray());
        Assert.DoesNotContain(history, h => h.IsCurrent);

        // Audit: one entry per real change, with before -> after.
        Assert.Equal(3, w.Audit.Descriptions.Count);
        Assert.Contains("(inherit) -> light", w.Audit.Descriptions[0]);
        Assert.Contains("light -> dark", w.Audit.Descriptions[1]);
        Assert.Contains("dark -> (inherit)", w.Audit.Descriptions[2]);
    }

    [PostgreSqlC1Fact]
    public async Task Invalid_keys_values_and_scopes_are_rejected()
    {
        var tenant = NewTenant();
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var w = await CreateAsync(db, tenant);

        Assert.Equal("UNKNOWN_KEY", (await Setter(w).Handle(new SetSetting_Command { Key = "no.such.key", Level = ConfigLevel.Group, Value = "1" }, default)).Code);
        Assert.Equal("INVALID_VALUE", (await Setter(w).Handle(new SetSetting_Command { Key = "ui.page_size", Level = ConfigLevel.Group, Value = "5000" }, default)).Code);
        Assert.Equal("NOT_FOUND", (await Setter(w).Handle(new SetSetting_Command { Key = "ui.page_size", Level = ConfigLevel.Shop, ScopeId = Guid.NewGuid(), Value = "30" }, default)).Code);
        Assert.Empty(w.Audit.Descriptions);

        // Effective: a counter of another shop, or a counter without its shop, is refused.
        var wrongCounter = await new GetEffectiveSettings_Handler(db, tenant, As(w.Owner), AllShopsScope.Instance, SettingRegistry.Default)
            .Handle(new GetEffectiveSettings_Query { ShopId = w.ShopA, CounterId = w.CounterB1 }, default);
        Assert.Equal("NOT_FOUND", wrongCounter.Code);
        var counterOnly = await new GetEffectiveSettings_Handler(db, tenant, As(w.Owner), AllShopsScope.Instance, SettingRegistry.Default)
            .Handle(new GetEffectiveSettings_Query { CounterId = w.CounterA1 }, default);
        Assert.Equal("INVALID_SCOPE", counterOnly.Code);

        // A cashier without a grant cannot read shop A's settings (real scope service).
        var cashierScope = new ShopScopeService(db, tenant, As(w.Cashier));
        var outOfScope = await new GetEffectiveSettings_Handler(db, tenant, As(w.Cashier), cashierScope, SettingRegistry.Default)
            .Handle(new GetEffectiveSettings_Query { ShopId = w.ShopA }, default);
        Assert.Equal("NOT_FOUND", outOfScope.Code);
    }

    [PostgreSqlC1Fact]
    public async Task Secret_values_are_never_returned_or_audited_in_clear()
    {
        var tenant = NewTenant();
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var w = await CreateAsync(db, tenant);

        var registry = new SettingRegistry(new[]
        {
            new SettingDefinition("test.api_key", SettingType.Text, "", new HashSet<ConfigLevel> { ConfigLevel.Group },
                "Test secret", MaxLength: 100, IsSecret: true),
        });
        const string secret = "s3cr3t-value-never-shown";

        var set = await Setter(w, registry).Handle(new SetSetting_Command { Key = "test.api_key", Level = ConfigLevel.Group, Value = secret }, default);
        Assert.Equal("***", set.Data!.Value);
        Assert.DoesNotContain(secret, w.Audit.Descriptions.Single());
        Assert.Contains("***", w.Audit.Descriptions.Single());

        var effective = await Effective(w, w.Owner, "test.api_key", registry: registry);
        Assert.Equal(("***", "Group"), (effective.Value, effective.Source));
    }
}