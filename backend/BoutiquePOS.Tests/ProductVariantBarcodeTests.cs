using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class ProductVariantBarcodeTests
{
    private static (string ConnectionString, string Suffix) GetConfig()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        var builder = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(string.Equals("boutiquepos_c1", builder.Database, StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        return (cs!, Guid.NewGuid().ToString("N")[8..]);
    }

    private static TenantContext NewTenant(Guid tid, string suffix)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "c3-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, NewTenant(tid, suffix));
    }

    private static async Task SeedOne(BoutiqueDbContext db, Guid tid, string suffix, string barcode)
    {
        var cat = new Category { TenantId = tid, Name = "Cat-" + suffix };
        db.Categories.Add(cat);
        var prod = new Product { TenantId = tid, Name = "P-" + suffix, ProductCode = "PC-" + suffix, CategoryId = cat.Id, GstRate = 5m, IsActive = true };
        db.Products.Add(prod);
        var v = new ProductVariant { TenantId = tid, ProductId = prod.Id, Sku = "S-" + suffix, SellingPrice = 1m, IsActive = true };
        db.ProductVariants.Add(v);
        db.ProductVariantBarcodes.Add(new ProductVariantBarcode { TenantId = tid, ProductVariantId = v.Id, Barcode = barcode });
        await db.SaveChangesAsync();
    }

    [ PostgreSqlC1Fact]
    public async Task Barcode_LeadingZerosArePreserved()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedOne(db, tid, suffix, "0001234567");
        var stored = await db.ProductVariantBarcodes.Where(b => b.TenantId == tid).Select(b => b.Barcode).ToListAsync();
        Assert.Single(stored);
        Assert.Equal("0001234567", stored[0]);

        await tx.RollbackAsync();
    }

    [ PostgreSqlC1Fact]
    public async Task DuplicateBarcode_WithinTenant_IsRejectedByUniqueIndex()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var cat = new Category { TenantId = tid, Name = "Cat-" + suffix };
        db.Categories.Add(cat);
        var prod = new Product { TenantId = tid, Name = "P-" + suffix, ProductCode = "PC-" + suffix, CategoryId = cat.Id, GstRate = 5m, IsActive = true };
        db.Products.Add(prod);
        var v1 = new ProductVariant { TenantId = tid, ProductId = prod.Id, Sku = "S1-" + suffix, SellingPrice = 1m, IsActive = true };
        var v2 = new ProductVariant { TenantId = tid, ProductId = prod.Id, Sku = "S2-" + suffix, SellingPrice = 1m, IsActive = true };
        db.ProductVariants.AddRange(v1, v2);
        await db.SaveChangesAsync();

        db.ProductVariantBarcodes.Add(new ProductVariantBarcode { TenantId = tid, ProductVariantId = v1.Id, Barcode = "DUP-" + suffix });
        await db.SaveChangesAsync();

        db.ProductVariantBarcodes.Add(new ProductVariantBarcode { TenantId = tid, ProductVariantId = v2.Id, Barcode = "DUP-" + suffix });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        await tx.RollbackAsync();
    }

    [ PostgreSqlC1Fact]
    public async Task DuplicateBarcode_AcrossDifferentTenants_IsAllowed()
    {
        var (cs, suffix) = GetConfig();
        var t1 = Guid.NewGuid();
        var t2 = Guid.NewGuid();

        await using (var db1 = NewDb(cs, t1, suffix))
        {
            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await SeedOne(db1, t1, suffix, "SAME-" + suffix);
            await tx1.RollbackAsync();
        }

        await using (var db2 = NewDb(cs, t2, suffix))
        {
            await using var tx2 = await db2.Database.BeginTransactionAsync();
            await SeedOne(db2, t2, suffix, "SAME-" + suffix);
            await tx2.RollbackAsync();
        }
    }

    [PostgreSqlC1Fact]
    public async Task Search_ByBarcode_ReturnsMatchingVariant()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var cat = new Category { TenantId = tid, Name = "Cat-" + suffix };
        db.Categories.Add(cat);
        var prod = new Product { TenantId = tid, Name = "Searchable " + suffix, ProductCode = "PC-SRCH-" + suffix, CategoryId = cat.Id, GstRate = 5m, IsActive = true };
        db.Products.Add(prod);
        var v = new ProductVariant { TenantId = tid, ProductId = prod.Id, Sku = "SKU-SRCH-" + suffix, SellingPrice = 100m, IsActive = true };
        db.ProductVariants.Add(v);
        await db.SaveChangesAsync();
        db.ProductVariantBarcodes.Add(new ProductVariantBarcode { TenantId = tid, ProductVariantId = v.Id, Barcode = "SRCH-" + suffix });
        await db.SaveChangesAsync();

        var tenant = NewTenant(tid, suffix);
        var handler = new BoutiquePOS.Application.Features.Billing.ProductSearch.SearchSellableProducts_Handler(db, tenant);
        var result = await handler.Handle(new BoutiquePOS.Application.Features.Billing.ProductSearch.SearchSellableProducts_Query { SearchTerm = "SRCH-" + suffix }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        var match = result.Data!.SingleOrDefault(r => r.ProductVariantId == v.Id);
        Assert.NotNull(match);
        Assert.Equal("SKU-SRCH-" + suffix, match!.Sku);

        await tx.RollbackAsync();
    }
}
