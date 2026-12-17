using BoutiquePOS.Application.Features.Products.GetAll;
using BoutiquePOS.Application.Features.Products.GetPage;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 5b-1: the Products page loads one page at a time.
public class W1_ProductPage_Tests
{
    // 7 active products (P0..P6, P6 is tax inclusive) and 1 inactive product; each test rolls back.
    private static async Task WithProducts(Func<BoutiqueDbContext, TenantContext, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);

        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "w1-page-" + tenantId.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenantId, Name = "Paints" };
        db.Categories.Add(category);
        for (var i = 0; i < 8; i++)
            db.Products.Add(new Product
            {
                TenantId = tenantId, CategoryId = category.Id, Name = $"Product {i}", ProductCode = $"P{i}",
                GstRate = 18m, IsTaxInclusive = i == 6, IsActive = i != 7,
            });
        await db.SaveChangesAsync();

        await test(db, tenant);
    }

    private static async Task<Product_GetPage_Response> GetPage(BoutiqueDbContext db, TenantContext tenant, int page, string? search = null)
        => (await new Product_GetPage_Handler(db, tenant)
            .Handle(new Product_GetPage_Query { Page = page, PageSize = 3, Search = search }, default)).Data!;

    [PostgreSqlC1Fact]
    public Task Pages_show_every_active_product_once() => WithProducts(async (db, tenant) =>
    {
        var codes = new List<string>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await GetPage(db, tenant, page);
            Assert.Equal(7, result.TotalCount);
            Assert.Equal(3, result.TotalPages);
            codes.AddRange(result.Items.Select(p => p.ProductCode));
        }
        Assert.Equal(new[] { "P0", "P1", "P2", "P3", "P4", "P5", "P6" }, codes);
    });

    [PostgreSqlC1Fact]
    public Task A_page_after_the_last_gives_the_last_page() => WithProducts(async (db, tenant) =>
    {
        var result = await GetPage(db, tenant, 99);
        Assert.Equal(3, result.Page);
        Assert.Equal("P6", Assert.Single(result.Items).ProductCode);
    });

    [PostgreSqlC1Fact]
    public Task Search_finds_name_or_code() => WithProducts(async (db, tenant) =>
    {
        Assert.Equal("P4", Assert.Single((await GetPage(db, tenant, 1, "product 4")).Items).ProductCode);
        Assert.Equal("P5", Assert.Single((await GetPage(db, tenant, 1, "p5")).Items).ProductCode);
        Assert.Empty((await GetPage(db, tenant, 1, "nothing")).Items);
    });

    // The edit form saves this value again. If it is missing, editing a product changes its price with tax.
    [PostgreSqlC1Fact]
    public Task Product_lists_include_the_tax_inclusive_flag() => WithProducts(async (db, tenant) =>
    {
        Assert.True(Assert.Single((await GetPage(db, tenant, 1, "p6")).Items).IsTaxInclusive);

        var all = (await new Product_GetAll_Handler(db, tenant).Handle(new Product_GetAll_Query(), default)).Data!;
        Assert.Equal("P6", Assert.Single(all, p => p.IsTaxInclusive).ProductCode);
    });
}