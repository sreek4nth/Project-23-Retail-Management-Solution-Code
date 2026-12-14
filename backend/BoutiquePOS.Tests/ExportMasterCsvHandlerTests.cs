// C3 master export - handler integration tests (Postgres, rollback-transaction style).

using BoutiquePOS.Application.Features.Catalog.Export;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class ExportMasterCsvHandlerTests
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
        t.SetTenant(tid, "c3-export-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static string[] Lines(string csv) =>
        csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    private static string HeaderLine(string csv) => Lines(csv)[0];

    // 15 columns after adding mrp (was 14):
    // product_code,product_name,category_name,brand_name,hsn_code,gst_rate,
    // tax_inclusive,sku,size,color,cost_price,selling_price,mrp,barcode,stock_quantity
    private const string ExpectedHeader =
        "product_code,product_name,category_name,brand_name,hsn_code,gst_rate,tax_inclusive,sku,size,color,cost_price,selling_price,mrp,barcode,stock_quantity";

    [PostgreSqlC1Fact]
    public async Task Export_EmitsHeaderAndOneRowPerVariant()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var cat = new Category { TenantId = tid, Name = "Cat-A", IsActive = true };
        var brand = new Brand { TenantId = tid, Name = "Brand-A", IsActive = true };
        db.Categories.Add(cat);
        db.Brands.Add(brand);
        await db.SaveChangesAsync();

        var prod = new Product
        {
            TenantId = tid,
            Name = "Widget",
            ProductCode = "PC-W",
            CategoryId = cat.Id,
            BrandId = brand.Id,
            HsnCode = "6109",
            GstRate = 5m,
            IsTaxInclusive = false,
            IsActive = true
        };
        db.Products.Add(prod);
        await db.SaveChangesAsync();

        db.ProductVariants.Add(new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "SKU-W-1",
            Size = "M",
            Color = "Blue",
            CostPrice = 100m,
            SellingPrice = 150m,
            IsActive = true
        });
        db.ProductVariants.Add(new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "SKU-W-2",
            Size = "L",
            Color = "Red",
            CostPrice = 110m,
            SellingPrice = 160m,
            IsActive = true
        });
        await db.SaveChangesAsync();

        var handler = new ExportMasterCsv_Handler(db, NewTenant(tid, suffix));
        var result = await handler.Handle(new ExportMasterCsv_Query(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var csv = result.Data!;
        Assert.Equal(ExpectedHeader, HeaderLine(csv));
        // Header + 2 data rows.
        Assert.Equal(3, Lines(csv).Length);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Export_OneVariant_AllCellsPopulated()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var cat = new Category { TenantId = tid, Name = "Cat-A", IsActive = true };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();
        var prod = new Product
        {
            TenantId = tid,
            Name = "Widget",
            ProductCode = "PC-W",
            CategoryId = cat.Id,
            HsnCode = "6109",
            GstRate = 5m,
            IsTaxInclusive = false,
            IsActive = true
        };
        db.Products.Add(prod);
        await db.SaveChangesAsync();
        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "SKU-W-1",
            Size = "M",
            Color = "Blue",
            CostPrice = 100m,
            SellingPrice = 150m,
            Mrp = 299m,
            IsActive = true
        };
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();

        var handler = new ExportMasterCsv_Handler(db, NewTenant(tid, suffix));
        var result = await handler.Handle(new ExportMasterCsv_Query(), CancellationToken.None);
        Assert.True(result.IsSuccess);

        // Row has 15 comma-separated cells (no quoted cells in this fixture).
        var row = Lines(result.Data!)[1];
        var cells = row.Split(',');
        Assert.Equal(15, cells.Length);
        Assert.Equal("PC-W", cells[0]);
        Assert.Equal("Widget", cells[1]);
        Assert.Equal("Cat-A", cells[2]);
        Assert.Equal("", cells[3]);            // brand_name blank (no brand on product)
        Assert.Equal("6109", cells[4]);
        Assert.Equal("5", cells[5]);
        Assert.Equal("false", cells[6]);
        Assert.Equal("SKU-W-1", cells[7]);
        Assert.Equal("M", cells[8]);
        Assert.Equal("Blue", cells[9]);
        Assert.Equal("100", cells[10]);
        Assert.Equal("150", cells[11]);
        Assert.Equal("299", cells[12]);        // mrp
        Assert.Equal("", cells[13]);           // barcode blank (none seeded)
        Assert.Equal("", cells[14]);           // stock blank (no InventoryStock)

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Export_MrpCell_BlankWhenNull()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var cat = new Category { TenantId = tid, Name = "Cat-N", IsActive = true };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();
        var prod = new Product
        {
            TenantId = tid,
            Name = "P",
            ProductCode = "PC",
            CategoryId = cat.Id,
            GstRate = 5m,
            IsTaxInclusive = false,
            IsActive = true
        };
        db.Products.Add(prod);
        await db.SaveChangesAsync();
        db.ProductVariants.Add(new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "SKU-1",
            CostPrice = 10m,
            SellingPrice = 20m,
            Mrp = null,
            IsActive = true
        });
        await db.SaveChangesAsync();

        var handler = new ExportMasterCsv_Handler(db, NewTenant(tid, suffix));
        var result = await handler.Handle(new ExportMasterCsv_Query(), CancellationToken.None);
        Assert.True(result.IsSuccess);

        var cells = Lines(result.Data!)[1].Split(',');
        Assert.Equal("", cells[12]); // mrp null -> blank

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Export_FormulaInjection_Neutralized()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var cat = new Category { TenantId = tid, Name = "Cat-E", IsActive = true };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();
        var prod = new Product
        {
            TenantId = tid,
            Name = "=EVIL()",
            ProductCode = "PC-E",
            CategoryId = cat.Id,
            GstRate = 5m,
            IsTaxInclusive = false,
            IsActive = true
        };
        db.Products.Add(prod);
        await db.SaveChangesAsync();
        db.ProductVariants.Add(new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "SKU-E",
            CostPrice = 10m,
            SellingPrice = 20m,
            IsActive = true
        });
        await db.SaveChangesAsync();

        var handler = new ExportMasterCsv_Handler(db, NewTenant(tid, suffix));
        var result = await handler.Handle(new ExportMasterCsv_Query(), CancellationToken.None);
        Assert.True(result.IsSuccess);

        // Product name cell must be neutralized with a leading apostrophe.
        Assert.Contains("'=EVIL()", result.Data!);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Export_TenantIsolation()
    {
        var (cs, suffix) = GetConfig();
        var tidA = Guid.NewGuid();
        var tidB = Guid.NewGuid();
        await using var dbA = NewDb(cs, tidA, suffix);
        await using var dbB = NewDb(cs, tidB, suffix);
        await using var txA = await dbA.Database.BeginTransactionAsync();
        await using var txB = await dbB.Database.BeginTransactionAsync();

        async Task SeedOne(BoutiqueDbContext db, Guid tid, string code)
        {
            var cat = new Category { TenantId = tid, Name = "Cat-" + code, IsActive = true };
            db.Categories.Add(cat);
            await db.SaveChangesAsync();
            var prod = new Product
            {
                TenantId = tid,
                Name = "P-" + code,
                ProductCode = "PC-" + code,
                CategoryId = cat.Id,
                GstRate = 5m,
                IsTaxInclusive = false,
                IsActive = true
            };
            db.Products.Add(prod);
            await db.SaveChangesAsync();
            db.ProductVariants.Add(new ProductVariant
            {
                TenantId = tid,
                ProductId = prod.Id,
                Sku = "SKU-" + code,
                CostPrice = 10m,
                SellingPrice = 20m,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        await SeedOne(dbA, tidA, "A" + suffix);
        await SeedOne(dbB, tidB, "B" + suffix);

        var handlerA = new ExportMasterCsv_Handler(dbA, NewTenant(tidA, suffix));
        var resA = await handlerA.Handle(new ExportMasterCsv_Query(), CancellationToken.None);
        Assert.True(resA.IsSuccess);
        Assert.Contains("PC-A" + suffix, resA.Data!);
        Assert.DoesNotContain("PC-B" + suffix, resA.Data!);

        await txA.RollbackAsync();
        await txB.RollbackAsync();
    }
}