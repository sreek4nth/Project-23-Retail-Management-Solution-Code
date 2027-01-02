using BoutiquePOS.Application.Features.Inventory.GetCurrentStock;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// ENH-31: current stock carries each item's category and brand (or none), so the page can filter and total by them.
// Read only; quantities, cost and the cost-visibility rule are unchanged.
public class ENH31_CurrentStockBrandCategory_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(User u) { UserId = u.Id; Role = u.Role.ToString(); }
        public Guid UserId { get; }
        public string Role { get; }
    }

    [PostgreSqlC1Fact]
    public async Task Current_stock_rows_name_their_category_and_brand()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var tenant = new TenantContext();
        var tid = Guid.NewGuid();
        tenant.SetTenant(tid, "enh31-" + tid.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var owner = new User { TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true };
        var paints = new Category { TenantId = tid, Name = "Paints" };
        var putty = new Category { TenantId = tid, Name = "Putty" };
        var brand = new Brand { TenantId = tid, Name = "Synthetic Colours" };
        var emulsion = new Product { TenantId = tid, Name = "Emulsion 20 L", ProductCode = "E31-EMU", HsnCode = "3209", CategoryId = paints.Id, BrandId = brand.Id, GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var wallPutty = new Product { TenantId = tid, Name = "Wall putty 40 kg", ProductCode = "E31-PUT", HsnCode = "3214", CategoryId = putty.Id, GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var v1 = new ProductVariant { TenantId = tid, ProductId = emulsion.Id, Sku = "E31-EMU-W", CostPrice = 1800m, SellingPrice = 2400m, IsActive = true };
        var v2 = new ProductVariant { TenantId = tid, ProductId = wallPutty.Id, Sku = "E31-PUT-40", CostPrice = 500m, SellingPrice = 650m, IsActive = true };
        db.Users.Add(owner);
        db.Categories.AddRange(paints, putty);
        db.Brands.Add(brand);
        db.Products.AddRange(emulsion, wallPutty);
        db.ProductVariants.AddRange(v1, v2);
        db.InventoryStocks.AddRange(
            new InventoryStock { TenantId = tid, ProductVariantId = v1.Id, QuantityOnHand = 4, LastUpdatedAt = DateTime.UtcNow },
            new InventoryStock { TenantId = tid, ProductVariantId = v2.Id, QuantityOnHand = 10, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var rows = (await new GetCurrentStock_Handler(db, tenant, new As(owner)).Handle(new GetCurrentStock_Query(), default)).Data!;

        var e = rows.Single(r => r.Sku == "E31-EMU-W");
        Assert.Equal(paints.Id, e.CategoryId);
        Assert.Equal("Paints", e.CategoryName);
        Assert.Equal(brand.Id, e.BrandId);
        Assert.Equal("Synthetic Colours", e.BrandName);
        Assert.Equal(7200m, e.InventoryValue);

        var p = rows.Single(r => r.Sku == "E31-PUT-40");
        Assert.Equal("Putty", p.CategoryName);
        Assert.Null(p.BrandId);
        Assert.Null(p.BrandName);
        Assert.Equal(5000m, p.InventoryValue);
    }
}
