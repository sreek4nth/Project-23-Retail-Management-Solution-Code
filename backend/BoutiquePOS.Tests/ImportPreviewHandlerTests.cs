using BoutiquePOS.Application.Features.Catalog.Import;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class ImportPreviewHandlerTests
{
    private static (string Cs, string Suffix) GetConfig()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        var b = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(
            string.Equals("boutiquepos_c1", b.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return (cs!, Guid.NewGuid().ToString("N")[..8]);
    }

    private static TenantContext NewTenant(Guid tid, string suffix)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "c3-import-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task SeedCategoryAndBrand(BoutiqueDbContext db, Guid tid, string suffix)
    {
        db.Categories.Add(new Category { TenantId = tid, Name = "Cat-" + suffix });
        db.Brands.Add(new Brand { TenantId = tid, Name = "Brand-" + suffix });
        await db.SaveChangesAsync();
    }

    private static ImportRowInput MakeRow(
        int rowNumber, string sku, string? barcode = null)
    {
        return new ImportRowInput
        {
            RowNumber = rowNumber,
            ProductCode = "PC-" + sku,
            ProductName = "Product " + sku,
            CategoryName = "", // filled by caller using suffix
            BrandName = null,
            HsnCode = "6109",
            GstRate = 5m,
            TaxInclusive = false,
            Sku = sku,
            Size = "M",
            Color = "Blue",
            CostPrice = 100m,
            SellingPrice = 150m,
            Barcode = barcode,
            StockQuantity = null
        };
    }

    [PostgreSqlC1Fact]
    public async Task Preview_AllValidRows_ReportsValid_AndWritesNothing()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedCategoryAndBrand(db, tid, suffix);

        var row1 = MakeRow(1, "SKU-A-" + suffix);
        row1.CategoryName = "Cat-" + suffix;
        var row2 = MakeRow(2, "SKU-B-" + suffix);
        row2.CategoryName = "Cat-" + suffix;

        var handler = new ImportPreview_Handler(db, NewTenant(tid, suffix));
        var result = await handler.Handle(
            new ImportPreview_Query { Rows = new List<ImportRowInput> { row1, row2 } },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(2, result.Data!.ValidRows);
        Assert.Equal(0, result.Data.InvalidRows);
        Assert.Equal(0, result.Data.DuplicateInFileRows);
        Assert.Equal(0, result.Data.DuplicateInDbRows);

        // Preview must not have written anything
        var productCount = await db.Products.IgnoreQueryFilters().CountAsync(p => p.TenantId == tid);
        Assert.Equal(0, productCount);
        var variantCount = await db.ProductVariants.IgnoreQueryFilters().CountAsync(v => v.TenantId == tid);
        Assert.Equal(0, variantCount);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Preview_MixedBatch_ClassifiesEachRow()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedCategoryAndBrand(db, tid, suffix);

        // Pre-seed an existing variant so one row is DuplicateInDb
        var existingCat = await db.Categories.IgnoreQueryFilters()
            .FirstAsync(c => c.TenantId == tid);
        var existingProduct = new Product
        {
            TenantId = tid,
            Name = "Existing Product " + suffix,
            ProductCode = "PC-EXIST-" + suffix,
            CategoryId = existingCat.Id,
            GstRate = 5m,
            IsActive = true
        };
        db.Products.Add(existingProduct);
        await db.SaveChangesAsync();
        db.ProductVariants.Add(new ProductVariant
        {
            TenantId = tid,
            ProductId = existingProduct.Id,
            Sku = "SKU-EXISTING-" + suffix,
            SellingPrice = 100m,
            IsActive = true
        });
        await db.SaveChangesAsync();

        // Row 1: valid
        var row1 = MakeRow(1, "SKU-NEW-" + suffix);
        row1.CategoryName = "Cat-" + suffix;

        // Row 2: duplicate SKU in-file (same as row 1)
        var row2 = MakeRow(2, "SKU-NEW-" + suffix);
        row2.CategoryName = "Cat-" + suffix;

        // Row 3: nonexistent category
        var row3 = MakeRow(3, "SKU-BADCAT-" + suffix);
        row3.CategoryName = "No-Such-Category-" + suffix;

        // Row 4: SKU already in DB
        var row4 = MakeRow(4, "SKU-EXISTING-" + suffix);
        row4.CategoryName = "Cat-" + suffix;

        var handler = new ImportPreview_Handler(db, NewTenant(tid, suffix));
        var result = await handler.Handle(
            new ImportPreview_Query { Rows = new List<ImportRowInput> { row1, row2, row3, row4 } },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        var rows = result.Data!.Rows;

        Assert.Equal(1, result.Data.ValidRows);
        Assert.Equal(1, result.Data.DuplicateInFileRows);
        Assert.Equal(1, result.Data.InvalidRows);
        Assert.Equal(1, result.Data.DuplicateInDbRows);

        Assert.Equal(ImportRowStatus.Valid, rows.Single(r => r.RowNumber == 1).Status);
        Assert.Equal(ImportRowStatus.DuplicateInFile, rows.Single(r => r.RowNumber == 2).Status);
        Assert.Equal(ImportRowStatus.Invalid, rows.Single(r => r.RowNumber == 3).Status);
        Assert.Contains("No-Such-Category-", rows.Single(r => r.RowNumber == 3).Errors[0]);
        Assert.Equal(ImportRowStatus.DuplicateInDb, rows.Single(r => r.RowNumber == 4).Status);
        Assert.True(rows.Single(r => r.RowNumber == 4).AlreadyImported);

        await tx.RollbackAsync();
    }
}