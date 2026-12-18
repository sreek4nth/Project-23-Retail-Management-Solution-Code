using BoutiquePOS.Application.Features.Catalog.Import;
using BoutiquePOS.Application.Features.Products;
using BoutiquePOS.Application.Features.Products.Create;
using BoutiquePOS.Application.Features.Products.Update;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 5c: company setting "catalog.brand_required" (default OFF, final rule DEC-06).
public class W1_BrandRule_Tests
{
    private sealed record World(BoutiqueDbContext Db, TenantContext Tenant, Guid TenantId, Category Category, Brand Brand, Product Product);

    // One category, one brand and one product without a brand; each test rolls back.
    private static async Task WithWorld(Func<World, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);

        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "w1-brand-" + tenantId.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenantId, Name = "Paints" };
        var brand = new Brand { TenantId = tenantId, Name = "Asian" };
        db.Categories.Add(category);
        db.Brands.Add(brand);
        var product = new Product { TenantId = tenantId, CategoryId = category.Id, Name = "Primer", ProductCode = "PR1", GstRate = 18m };
        db.Products.Add(product);
        await db.SaveChangesAsync();

        await test(new World(db, tenant, tenantId, category, brand, product));
    }

    private static async Task SetBrandRequired(World w, string? value)
    {
        w.Db.ConfigurationValues.Add(new ConfigurationValue
        {
            TenantId = w.TenantId, Key = BrandRule.SettingKey, Level = ConfigLevel.Group, ScopeId = Guid.Empty,
            Value = value, Version = 1, IsCurrent = true, ChangedByUserId = Guid.NewGuid(),
        });
        await w.Db.SaveChangesAsync();
    }

    private static Product_Create_Command NewProduct(World w, Guid? brandId) => new()
    {
        Name = "Emulsion", ProductCode = "EM1", CategoryId = w.Category.Id, BrandId = brandId, GstRate = 18m,
    };

    private static Product_Update_Command Edit(World w, Guid? brandId) => new()
    {
        Id = w.Product.Id, Name = "Primer", ProductCode = "PR1", CategoryId = w.Category.Id, BrandId = brandId, GstRate = 18m,
    };

    private static ImportRowInput Row(World w, string? brand) => new()
    {
        RowNumber = 1, ProductCode = "IMP1", ProductName = "Imported", CategoryName = w.Category.Name, BrandName = brand,
        GstRate = 18m, TaxInclusive = false, Sku = "IMP-1", CostPrice = 50m, SellingPrice = 80m,
    };

    [PostgreSqlC1Fact]
    public Task Brand_is_optional_by_default() => WithWorld(async w =>
    {
        Assert.False(await BrandRule.IsRequiredAsync(w.Db, w.TenantId, default));
        Assert.True((await new Product_Create_Handler(w.Db, w.Tenant).Handle(NewProduct(w, null), default)).IsSuccess);
        Assert.True((await new Product_Update_Handler(w.Db, w.Tenant).Handle(Edit(w, null), default)).IsSuccess);
    });

    [PostgreSqlC1Fact]
    public Task Cleared_setting_uses_the_default() => WithWorld(async w =>
    {
        await SetBrandRequired(w, null);
        Assert.False(await BrandRule.IsRequiredAsync(w.Db, w.TenantId, default));
    });

    [PostgreSqlC1Fact]
    public Task When_required_create_and_edit_need_a_brand() => WithWorld(async w =>
    {
        await SetBrandRequired(w, "true");

        var create = await new Product_Create_Handler(w.Db, w.Tenant).Handle(NewProduct(w, null), default);
        Assert.False(create.IsSuccess);
        Assert.Equal("BRAND_REQUIRED", create.Code);
        var edit = await new Product_Update_Handler(w.Db, w.Tenant).Handle(Edit(w, null), default);
        Assert.False(edit.IsSuccess);
        Assert.Equal("BRAND_REQUIRED", edit.Code);

        Assert.True((await new Product_Create_Handler(w.Db, w.Tenant).Handle(NewProduct(w, w.Brand.Id), default)).IsSuccess);
        Assert.True((await new Product_Update_Handler(w.Db, w.Tenant).Handle(Edit(w, w.Brand.Id), default)).IsSuccess);
    });

    [PostgreSqlC1Fact]
    public Task When_required_import_rows_need_a_brand() => WithWorld(async w =>
    {
        var handler = new ImportPreview_Handler(w.Db, w.Tenant);
        var before = await handler.Handle(new ImportPreview_Query { Rows = { Row(w, null) } }, default);
        Assert.Equal(ImportRowStatus.Valid, Assert.Single(before.Data!.Rows).Status);

        await SetBrandRequired(w, "true");
        var withoutBrand = Assert.Single((await handler.Handle(new ImportPreview_Query { Rows = { Row(w, null) } }, default)).Data!.Rows);
        Assert.Equal(ImportRowStatus.Invalid, withoutBrand.Status);
        Assert.Contains("brand is required.", withoutBrand.Errors);

        var withBrand = await handler.Handle(new ImportPreview_Query { Rows = { Row(w, "asian") } }, default);
        Assert.Equal(ImportRowStatus.Valid, Assert.Single(withBrand.Data!.Rows).Status);
    });
}