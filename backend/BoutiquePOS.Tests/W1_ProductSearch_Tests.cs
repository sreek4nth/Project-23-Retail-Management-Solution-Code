using BoutiquePOS.Application.Features.Billing.ProductSearch;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 5a (GAP-W0-002): search returns a limited list, and an exact barcode, SKU or code comes first.
public class W1_ProductSearch_Tests
{
    private const string Exact = "8901000001001";

    // 60 items that only contain the searched text, and one exact item whose name sorts last.
    private static async Task<List<SearchSellableProducts_Response>> SearchWithExact(
        string? term, string targetCode, string targetSku, string targetBarcode)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);

        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "w1-search-" + tenantId.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenantId, Name = "Search" };
        db.Categories.Add(category);

        void Add(string name, string code, string sku, string barcode)
        {
            var product = new Product { TenantId = tenantId, Name = name, ProductCode = code, CategoryId = category.Id, GstRate = 18m };
            var variant = new ProductVariant { TenantId = tenantId, ProductId = product.Id, Sku = sku, SellingPrice = 10m };
            db.Products.Add(product);
            db.ProductVariants.Add(variant);
            db.ProductVariantBarcodes.Add(new ProductVariantBarcode { TenantId = tenantId, ProductVariantId = variant.Id, Barcode = barcode });
        }

        for (var i = 0; i < 60; i++)
            Add($"Item {i:00}", $"CODE-{i}", $"SKU-{i}", $"{Exact}{i:00}");
        Add("Zinc target", targetCode, targetSku, targetBarcode);
        await db.SaveChangesAsync();

        var result = await new SearchSellableProducts_Handler(db, tenant)
            .Handle(new SearchSellableProducts_Query { SearchTerm = term }, default);
        return result.Data!;
    }

    [PostgreSqlC1Fact]
    public async Task Search_without_text_is_limited()
    {
        var rows = await SearchWithExact(null, "T-CODE", "T-SKU", "T-BARCODE");
        Assert.Equal(SearchSellableProducts_Handler.MaxResults, rows.Count);
        Assert.Equal("Item 00", rows[0].ProductName);
    }

    [PostgreSqlC1Fact]
    public async Task Exact_barcode_comes_first_and_is_not_cut_off()
    {
        var rows = await SearchWithExact(Exact, "T-CODE", "T-SKU", Exact);
        Assert.Equal(SearchSellableProducts_Handler.MaxResults, rows.Count);
        Assert.Equal("Zinc target", rows[0].ProductName);
    }

    [PostgreSqlC1Fact]
    public async Task Exact_sku_comes_first()
    {
        var rows = await SearchWithExact(Exact, "T-CODE", Exact, "T-BARCODE");
        Assert.Equal("Zinc target", rows[0].ProductName);
    }

    [PostgreSqlC1Fact]
    public async Task Exact_product_code_comes_first()
    {
        var rows = await SearchWithExact(Exact, Exact, "T-SKU", "T-BARCODE");
        Assert.Equal("Zinc target", rows[0].ProductName);
    }
}