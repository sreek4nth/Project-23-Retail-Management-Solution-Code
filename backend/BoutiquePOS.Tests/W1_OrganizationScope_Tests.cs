using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 2a (NR-01): organisation scope. Validator tests need no database;
// handler tests run against boutiquepos_c1 inside a rolled-back transaction.

public class W1_OrganizationScope_Validation_Tests
{
    [Theory]
    [InlineData("SHOP-A", true)]
    [InlineData("shop-a", true)]          // normalised to upper case
    [InlineData("", false)]
    [InlineData("SHOP A", false)]         // space not allowed
    [InlineData("ABCDEFGHIJKLMNOPQRSTU", false)] // 21 characters
    public void Shop_code_rules(string code, bool valid)
    {
        var result = new CreateShop_Validator().Validate(new CreateShop_Command
        {
            LegalEntityId = Guid.NewGuid(), Code = code, Name = "Shop",
        });
        Assert.Equal(valid, result.IsValid);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("29ABCDE1234F1Z5", true)]
    [InlineData("29abcde1234f1z5", true)] // normalised to upper case
    [InlineData("29ABCDE1234F1Z", false)] // 14 characters
    [InlineData("AB1234567890123", false)] // state code not numeric
    public void Gstin_shape_rules(string? gstin, bool valid)
    {
        var result = new CreateLegalEntity_Validator().Validate(new CreateLegalEntity_Command
        {
            Name = "Entity", Gstin = gstin,
        });
        Assert.Equal(valid, result.IsValid);
    }

    [Fact]
    public void Location_requires_shop_and_known_kind()
    {
        var result = new CreateShopLocation_Validator().Validate(new CreateShopLocation_Command
        {
            Kind = (ShopLocationKind)99, ShopId = Guid.Empty, Code = "C1", Name = "Counter 1",
        });
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "Kind");
        Assert.Contains(result.Errors, e => e.PropertyName == "ShopId");
    }
}

public class W1_OrganizationScope_Db_Tests
{
    private static string Cs()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1",
            new NpgsqlConnectionStringBuilder(cs).Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return cs!;
    }

    private static TenantContext Tenant(Guid tid)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "w1-org-" + tid.ToString("N")[..8]);
        return t;
    }

    private static BoutiqueDbContext Db(string cs, TenantContext tenant) =>
        new(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);

    [PostgreSqlC1Fact]
    public async Task Owner_builds_two_shops_with_godowns_and_counters()
    {
        var cs = Cs();
        var tenant = Tenant(Guid.NewGuid());
        await using var db = Db(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var sfx = Guid.NewGuid().ToString("N")[..6];

        var entity = await new CreateLegalEntity_Handler(db, tenant)
            .Handle(new CreateLegalEntity_Command { Name = "Entity " + sfx, Gstin = "29abcde1234f1z5" }, default);
        Assert.True(entity.IsSuccess, entity.Error);
        Assert.Null(entity.Data!.ParentId);

        var shopHandler = new CreateShop_Handler(db, tenant);
        var shopA = await shopHandler.Handle(new CreateShop_Command { LegalEntityId = entity.Data!.Id, Code = "shop-a", Name = "Shop A" }, default);
        var shopB = await shopHandler.Handle(new CreateShop_Command { LegalEntityId = entity.Data!.Id, Code = "SHOP-B", Name = "Shop B" }, default);
        Assert.True(shopA.IsSuccess, shopA.Error);
        Assert.True(shopB.IsSuccess, shopB.Error);
        Assert.Equal("SHOP-A", shopA.Data!.Code);

        var loc = new CreateShopLocation_Handler(db, tenant);
        Assert.True((await loc.Handle(new CreateShopLocation_Command { Kind = ShopLocationKind.Godown, ShopId = shopA.Data!.Id, Code = "G1", Name = "Main godown" }, default)).IsSuccess);
        Assert.True((await loc.Handle(new CreateShopLocation_Command { Kind = ShopLocationKind.Counter, ShopId = shopA.Data!.Id, Code = "C1", Name = "Counter 1" }, default)).IsSuccess);
        // Same counter code in a different shop is allowed.
        Assert.True((await loc.Handle(new CreateShopLocation_Command { Kind = ShopLocationKind.Counter, ShopId = shopB.Data!.Id, Code = "C1", Name = "Counter 1" }, default)).IsSuccess);

        var tree = await new GetOrganizationStructure_Handler(db, tenant, AllShopsScope.Instance).Handle(new GetOrganizationStructure_Query(), default);
        var node = Assert.Single(tree.Data!);
        Assert.Equal("29ABCDE1234F1Z5", node.Gstin);
        Assert.Equal(new[] { "SHOP-A", "SHOP-B" }, node.Shops.Select(s => s.Code).ToArray());
        Assert.Single(node.Shops[0].Godowns);
        Assert.Single(node.Shops[0].Counters);
        Assert.Empty(node.Shops[1].Godowns);
        Assert.Single(node.Shops[1].Counters);
    }

    [PostgreSqlC1Fact]
    public async Task Duplicate_codes_are_rejected_within_their_scope()
    {
        var cs = Cs();
        var tenant = Tenant(Guid.NewGuid());
        await using var db = Db(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var entity = await new CreateLegalEntity_Handler(db, tenant).Handle(new CreateLegalEntity_Command { Name = "Dup Entity" }, default);
        var again = await new CreateLegalEntity_Handler(db, tenant).Handle(new CreateLegalEntity_Command { Name = "Dup Entity" }, default);
        Assert.False(again.IsSuccess);
        Assert.Equal("DUPLICATE", again.Code);

        var shops = new CreateShop_Handler(db, tenant);
        var shop = await shops.Handle(new CreateShop_Command { LegalEntityId = entity.Data!.Id, Code = "S1", Name = "One" }, default);
        var dupShop = await shops.Handle(new CreateShop_Command { LegalEntityId = entity.Data!.Id, Code = "s1", Name = "Two" }, default);
        Assert.False(dupShop.IsSuccess);
        Assert.Equal("DUPLICATE", dupShop.Code);

        var loc = new CreateShopLocation_Handler(db, tenant);
        await loc.Handle(new CreateShopLocation_Command { Kind = ShopLocationKind.Godown, ShopId = shop.Data!.Id, Code = "G1", Name = "G" }, default);
        var dupGodown = await loc.Handle(new CreateShopLocation_Command { Kind = ShopLocationKind.Godown, ShopId = shop.Data!.Id, Code = "g1", Name = "G again" }, default);
        Assert.Equal("DUPLICATE", dupGodown.Code);
    }

    [PostgreSqlC1Fact]
    public async Task Another_group_cannot_see_or_attach_to_this_groups_records()
    {
        var cs = Cs();
        var tenantA = Tenant(Guid.NewGuid());
        var tenantB = Tenant(Guid.NewGuid());

        await using var dbA = Db(cs, tenantA);
        await using var tx = await dbA.Database.BeginTransactionAsync();
        var entityA = await new CreateLegalEntity_Handler(dbA, tenantA).Handle(new CreateLegalEntity_Command { Name = "Group A entity" }, default);
        var shopA = await new CreateShop_Handler(dbA, tenantA).Handle(new CreateShop_Command { LegalEntityId = entityA.Data!.Id, Code = "A1", Name = "A shop" }, default);

        // Same connection and transaction, different tenant context: B must not see or use A's records.
        await using var dbB = new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(dbA.Database.GetDbConnection()).Options, tenantB);
        await dbB.Database.UseTransactionAsync(tx.GetDbTransaction());

        var shopUnderA = await new CreateShop_Handler(dbB, tenantB).Handle(new CreateShop_Command { LegalEntityId = entityA.Data!.Id, Code = "B1", Name = "B shop" }, default);
        Assert.Equal("NOT_FOUND", shopUnderA.Code);

        var counterUnderA = await new CreateShopLocation_Handler(dbB, tenantB).Handle(new CreateShopLocation_Command { Kind = ShopLocationKind.Counter, ShopId = shopA.Data!.Id, Code = "C1", Name = "C" }, default);
        Assert.Equal("NOT_FOUND", counterUnderA.Code);

        var treeB = await new GetOrganizationStructure_Handler(dbB, tenantB,AllShopsScope.Instance).Handle(new GetOrganizationStructure_Query { IncludeInactive = true }, default);
        Assert.Empty(treeB.Data!);
    }
}