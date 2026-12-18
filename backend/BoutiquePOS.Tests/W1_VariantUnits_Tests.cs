using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Units;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 6b: units of an item (test units only; real units are DEC-06 / DEC-04).
public class W1_VariantUnits_Tests
{
    // -- Exact conversion (no database) --------------------------------------------
    [Theory]
    [InlineData("2", "12", 0, 0, "24")]      // 2 BOX x 12 = 24 PCS
    [InlineData("0.5", "12", 1, 0, "6")]     // half a box = 6 PCS
    [InlineData("1.25", "1000", 3, 0, "1250")] // 1.25 KG = 1250 G
    [InlineData("250", "0.001", 0, 3, "0.25")] // 250 G = 0.250 KG
    public void Converts_exactly(string qty, string factor, int unitDecimals, int baseDecimals, string expected)
    {
        var (baseQty, error) = UnitConversion.ToBase(decimal.Parse(qty), "U", unitDecimals, decimal.Parse(factor), "B", baseDecimals);
        Assert.Null(error);
        Assert.Equal(decimal.Parse(expected), baseQty);
    }

    [Theory]
    [InlineData("0.1", "12", 1, 0)]   // 0.1 BOX = 1.2 PCS, PCS has no decimals
    [InlineData("1.5", "12", 0, 0)]   // BOX allows no decimals
    [InlineData("1", "0", 0, 0)]      // factor 0
    [InlineData("1", "-12", 0, 0)]    // negative factor
    public void Refuses_what_does_not_convert_exactly(string qty, string factor, int unitDecimals, int baseDecimals)
    {
        var (baseQty, error) = UnitConversion.ToBase(decimal.Parse(qty), "BOX", unitDecimals, decimal.Parse(factor), "PCS", baseDecimals);
        Assert.Null(baseQty);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("12", 0, true)]
    [InlineData("12.5", 0, false)]       // 1 BOX would be 12.5 PCS
    [InlineData("0.001", 3, true)]
    [InlineData("0.0000001", 3, false)]  // more than 6 decimals
    [InlineData("0", 0, false)]
    public void Factor_rules(string factor, int baseDecimals, bool valid)
        => Assert.Equal(valid, UnitConversion.CheckFactor(decimal.Parse(factor), "PCS", baseDecimals) is null);

    // -- With the database ---------------------------------------------------------
    private sealed record World(BoutiqueDbContext Db, TenantContext Tenant, Guid ProductId, Guid VariantId,
        Guid Pcs, Guid Box, Guid Kg, Guid OldUnit);

    // One product and variant, units PCS (0 dec), BOX (0 dec), KG (3 dec) and an inactive unit. Rolls back.
    private static async Task WithWorld(Func<World, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);

        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "w1-vunit-" + tenantId.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenantId, Name = "Paints" };
        var product = new Product { TenantId = tenantId, CategoryId = category.Id, Name = "Primer", ProductCode = "PR1", GstRate = 18m };
        var variant = new ProductVariant { TenantId = tenantId, ProductId = product.Id, Sku = "PR1-1L", CostPrice = 50m, SellingPrice = 80m };
        var pcs = new UnitOfMeasure { TenantId = tenantId, Code = "PCS", Name = "Pieces", DecimalPlaces = 0 };
        var box = new UnitOfMeasure { TenantId = tenantId, Code = "BOX", Name = "Box", DecimalPlaces = 0 };
        var kg = new UnitOfMeasure { TenantId = tenantId, Code = "KG", Name = "Kilogram", DecimalPlaces = 3 };
        var old = new UnitOfMeasure { TenantId = tenantId, Code = "OLD", Name = "Old", DecimalPlaces = 0, IsActive = false };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.UnitsOfMeasure.AddRange(pcs, box, kg, old);
        await db.SaveChangesAsync();

        await test(new World(db, tenant, product.Id, variant.Id, pcs.Id, box.Id, kg.Id, old.Id));
    }

    private static Task<Result<List<VariantUnitDto>>> SetBase(World w, Guid unitId) =>
        new VariantUnits_SetBase_Handler(w.Db, w.Tenant).Handle(
            new VariantUnits_SetBase_Command { ProductId = w.ProductId, VariantId = w.VariantId, UnitId = unitId }, default);

    private static Task<Result<List<VariantUnitDto>>> Add(World w, Guid unitId, decimal factor) =>
        new VariantUnits_Add_Handler(w.Db, w.Tenant).Handle(
            new VariantUnits_Add_Command { ProductId = w.ProductId, VariantId = w.VariantId, UnitId = unitId, Factor = factor }, default);

    [PostgreSqlC1Fact]
    public Task Base_unit_is_set_once() => WithWorld(async w =>
    {
        var first = await SetBase(w, w.Pcs);
        Assert.True(first.IsSuccess);
        var row = Assert.Single(first.Data!);
        Assert.True(row.IsBase);
        Assert.Equal(1m, row.Factor);

        Assert.Equal("BASE_ALREADY_SET", (await SetBase(w, w.Box)).Code);
    });

    [PostgreSqlC1Fact]
    public Task Extra_units_need_a_base_unit_and_a_valid_factor() => WithWorld(async w =>
    {
        Assert.Equal("BASE_NOT_SET", (await Add(w, w.Box, 12m)).Code);

        await SetBase(w, w.Pcs);
        Assert.Equal("INVALID_FACTOR", (await Add(w, w.Box, 12.5m)).Code);   // 1 BOX would be 12.5 PCS
        Assert.Equal("DUPLICATE_UNIT", (await Add(w, w.Pcs, 2m)).Code);      // already the base unit
        Assert.Equal("UNIT_NOT_FOUND", (await Add(w, w.OldUnit, 2m)).Code);  // inactive unit

        var added = await Add(w, w.Box, 12m);
        Assert.True(added.IsSuccess);
        Assert.Equal(new[] { "PCS", "BOX" }, added.Data!.Select(u => u.Code)); // base first
        Assert.Equal("DUPLICATE_UNIT", (await Add(w, w.Box, 6m)).Code);
    });

    [PostgreSqlC1Fact]
    public Task Extra_unit_factor_can_change_and_it_can_be_removed_but_the_base_cannot() => WithWorld(async w =>
    {
        var basePcs = Assert.Single((await SetBase(w, w.Pcs)).Data!);
        var box = (await Add(w, w.Box, 12m)).Data!.Single(u => u.Code == "BOX");

        var changed = await new VariantUnits_ChangeFactor_Handler(w.Db, w.Tenant).Handle(
            new VariantUnits_ChangeFactor_Command { ProductId = w.ProductId, VariantId = w.VariantId, Id = box.Id, Factor = 24m }, default);
        Assert.Equal(24m, changed.Data!.Single(u => u.Code == "BOX").Factor);

        var removeBase = await new VariantUnits_Remove_Handler(w.Db, w.Tenant).Handle(
            new VariantUnits_Remove_Command { ProductId = w.ProductId, VariantId = w.VariantId, Id = basePcs.Id }, default);
        Assert.Equal("BASE_CANNOT_REMOVE", removeBase.Code);

        var removed = await new VariantUnits_Remove_Handler(w.Db, w.Tenant).Handle(
            new VariantUnits_Remove_Command { ProductId = w.ProductId, VariantId = w.VariantId, Id = box.Id }, default);
        Assert.Equal("PCS", Assert.Single(removed.Data!).Code);
    });

    [PostgreSqlC1Fact]
    public Task Weight_base_unit_allows_decimal_factors() => WithWorld(async w =>
    {
        await SetBase(w, w.Kg);
        var gram = new UnitOfMeasure { Code = "G", Name = "Gram", DecimalPlaces = 0 };
        w.Db.UnitsOfMeasure.Add(gram);
        await w.Db.SaveChangesAsync();

        Assert.True((await Add(w, gram.Id, 0.001m)).IsSuccess); // 1 G = 0.001 KG
    });

    [PostgreSqlC1Fact]
    public Task Variant_of_another_product_or_company_is_not_found() => WithWorld(async w =>
    {
        var wrongProduct = await new VariantUnits_Get_Handler(w.Db, w.Tenant).Handle(
            new VariantUnits_Get_Query { ProductId = Guid.NewGuid(), VariantId = w.VariantId }, default);
        Assert.Equal("NOT_FOUND", wrongProduct.Code);

        var other = new TenantContext();
        other.SetTenant(Guid.NewGuid(), "w1-vunit-other");
        var otherCompany = await new VariantUnits_SetBase_Handler(w.Db, other).Handle(
            new VariantUnits_SetBase_Command { ProductId = w.ProductId, VariantId = w.VariantId, UnitId = w.Pcs }, default);
        Assert.Equal("NOT_FOUND", otherCompany.Code);
    });

    [PostgreSqlC1Fact]
    public Task Database_allows_only_one_base_unit() => WithWorld(async w =>
    {
        await SetBase(w, w.Pcs);
        w.Db.ProductVariantUnits.Add(new ProductVariantUnit { ProductVariantId = w.VariantId, UnitOfMeasureId = w.Box, Factor = 1m, IsBase = true });
        await Assert.ThrowsAsync<DbUpdateException>(() => w.Db.SaveChangesAsync());
    });
}
