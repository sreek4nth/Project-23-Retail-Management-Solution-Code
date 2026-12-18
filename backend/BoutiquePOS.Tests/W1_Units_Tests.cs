using BoutiquePOS.Application.Features.Units;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 6a: units list (test units only; real units are DEC-06 / DEC-04).
public class W1_Units_Tests
{
    [Theory]
    [InlineData("BOX", "Box", 0, true)]
    [InlineData("kg", "Kilogram", 3, true)]
    [InlineData("", "Box", 0, false)]
    [InlineData("BOX 12", "Box", 0, false)]
    [InlineData("ABCDEFGHIJK", "Too long code", 0, false)]
    [InlineData("BOX", "", 0, false)]
    [InlineData("KG", "Kilogram", 4, false)]
    [InlineData("KG", "Kilogram", -1, false)]
    public void Create_rules(string code, string name, int decimals, bool valid)
    {
        var result = new Unit_Create_Validator().Validate(new Unit_Create_Command { Code = code, Name = name, DecimalPlaces = decimals });
        Assert.Equal(valid, result.IsValid);
    }

    // Each test gets its own tenant and rolls back.
    private static async Task WithDb(Func<BoutiqueDbContext, TenantContext, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);

        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "w1-unit-" + tenantId.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        await test(db, tenant);
    }

    private static Task<BoutiquePOS.Application.Common.Result<UnitDto>> Create(BoutiqueDbContext db, TenantContext tenant, string code, int decimals = 0)
        => new Unit_Create_Handler(db, tenant).Handle(new Unit_Create_Command { Code = code, Name = code + " name", DecimalPlaces = decimals }, default);

    private static async Task<List<UnitDto>> List(BoutiqueDbContext db, TenantContext tenant, bool? isActive = true)
        => (await new Unit_GetAll_Handler(db, tenant).Handle(new Unit_GetAll_Query { IsActive = isActive }, default)).Data!;

    [PostgreSqlC1Fact]
    public Task Code_is_saved_in_capitals_and_cannot_repeat() => WithDb(async (db, tenant) =>
    {
        var box = await Create(db, tenant, " box ");
        Assert.True(box.IsSuccess);
        Assert.Equal("BOX", box.Data!.Code);

        var again = await Create(db, tenant, "Box");
        Assert.False(again.IsSuccess);
        Assert.Equal("DUPLICATE_CODE", again.Code);
    });

    [PostgreSqlC1Fact]
    public Task Inactive_code_cannot_be_reused() => WithDb(async (db, tenant) =>
    {
        var box = (await Create(db, tenant, "BOX")).Data!;
        await new Unit_SetActive_Handler(db, tenant).Handle(new Unit_SetActive_Command { Id = box.Id, IsActive = false }, default);

        Assert.Empty(await List(db, tenant));
        Assert.Single(await List(db, tenant, isActive: false));
        Assert.Equal("DUPLICATE_CODE", (await Create(db, tenant, "BOX")).Code);
    });

    [PostgreSqlC1Fact]
    public Task Update_changes_name_and_decimals_but_not_code() => WithDb(async (db, tenant) =>
    {
        var kg = (await Create(db, tenant, "KG", 3)).Data!;
        var updated = await new Unit_Update_Handler(db, tenant)
            .Handle(new Unit_Update_Command { Id = kg.Id, Name = "Kilogram", DecimalPlaces = 2 }, default);

        Assert.True(updated.IsSuccess);
        Assert.Equal("KG", updated.Data!.Code);
        Assert.Equal("Kilogram", updated.Data.Name);
        Assert.Equal(2, updated.Data.DecimalPlaces);
    });

    [PostgreSqlC1Fact]
    public Task List_is_in_code_order() => WithDb(async (db, tenant) =>
    {
        await Create(db, tenant, "PCS");
        await Create(db, tenant, "BOX");
        await Create(db, tenant, "KG", 3);
        Assert.Equal(new[] { "BOX", "KG", "PCS" }, (await List(db, tenant)).Select(u => u.Code));
    });

    [PostgreSqlC1Fact]
    public Task Another_company_cannot_see_or_change_the_unit() => WithDb(async (db, tenant) =>
    {
        var box = (await Create(db, tenant, "BOX")).Data!;

        var other = new TenantContext();
        other.SetTenant(Guid.NewGuid(), "w1-unit-other");
        Assert.Empty(await List(db, other));
        var change = await new Unit_Update_Handler(db, other)
            .Handle(new Unit_Update_Command { Id = box.Id, Name = "Hacked", DecimalPlaces = 0 }, default);
        Assert.Equal("NOT_FOUND", change.Code);
    });

    [PostgreSqlC1Fact]
    public Task Database_refuses_more_than_3_decimals() => WithDb(async (db, tenant) =>
    {
        db.UnitsOfMeasure.Add(new BoutiquePOS.Domain.Entities.Catalog.UnitOfMeasure { Code = "BAD", Name = "Bad", DecimalPlaces = 4 });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    });
}
