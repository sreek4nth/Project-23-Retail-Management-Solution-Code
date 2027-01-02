using BoutiquePOS.Application.Features.Inventory.StockPlaces;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// ENH-31b: Stock by place filters by category and brand on the server (the list is paged), gives each row its
// category and brand, and lists every category and brand of active items for the filter boxes.
public class ENH31b_StockByPlaceFilters_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id) { UserId = id; }
        public Guid UserId { get; }
        public string Role => "BoutiqueOwner";
    }

    [PostgreSqlC1Fact]
    public async Task Stock_by_place_filters_by_category_and_brand_and_lists_the_options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var tenant = new TenantContext();
        var tid = Guid.NewGuid();
        tenant.SetTenant(tid, "enh31b-" + tid.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var owner = new User { TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true };
        var entity = new LegalEntity { TenantId = tid, Name = "Demo Paints Pvt Ltd" };
        var shop = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Main shop" };
        var paints = new Category { TenantId = tid, Name = "Paints" };
        var putty = new Category { TenantId = tid, Name = "Putty" };
        var synth = new Brand { TenantId = tid, Name = "Synthetic Colours" };
        var demo = new Brand { TenantId = tid, Name = "Demo Brand" };
        Product P(string code, string name, Category c, Brand? b) => new()
        {
            TenantId = tid, Name = name, ProductCode = code, HsnCode = "3209", CategoryId = c.Id, BrandId = b?.Id,
            GstRate = 18m, IsTaxInclusive = true, IsActive = true,
        };
        var p1 = P("E31B-EMU", "Emulsion 20 L", paints, synth);
        var p2 = P("E31B-ENA", "Enamel 1 L", paints, demo);
        var p3 = P("E31B-PUT", "Wall putty 40 kg", putty, null);
        ProductVariant V(Product p, string sku) => new() { TenantId = tid, ProductId = p.Id, Sku = sku, CostPrice = 100m, SellingPrice = 150m, IsActive = true };
        var v1 = V(p1, "E31B-EMU-W"); var v2 = V(p2, "E31B-ENA-B"); var v3 = V(p3, "E31B-PUT-40");
        db.Users.Add(owner);
        db.LegalEntities.Add(entity);
        db.Shops.Add(shop);
        db.Categories.AddRange(paints, putty);
        db.Brands.AddRange(synth, demo);
        db.Products.AddRange(p1, p2, p3);
        db.ProductVariants.AddRange(v1, v2, v3);
        db.InventoryStocks.AddRange(
            new InventoryStock { TenantId = tid, ProductVariantId = v1.Id, QuantityOnHand = 4, LastUpdatedAt = DateTime.UtcNow },
            new InventoryStock { TenantId = tid, ProductVariantId = v2.Id, QuantityOnHand = 6, LastUpdatedAt = DateTime.UtcNow },
            new InventoryStock { TenantId = tid, ProductVariantId = v3.Id, QuantityOnHand = 10, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        async Task<StockAtPlace_Response> Ask(Guid? categoryId = null, Guid? brandId = null, bool noBrand = false)
        {
            var r = await new GetStockAtPlace_Handler(db, tenant, new As(owner.Id)).Handle(new GetStockAtPlace_Query
            {
                Kind = StockLocationKind.Shop, LocationId = shop.Id, CategoryId = categoryId, BrandId = brandId, NoBrand = noBrand,
            }, default);
            Assert.True(r.IsSuccess, r.Error);
            return r.Data!;
        }

        var all = await Ask();
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(new[] { "Paints", "Putty" }, all.Categories.Select(c => c.Name));
        Assert.Equal(new[] { "Demo Brand", "Synthetic Colours" }, all.Brands.Select(b => b.Name));
        Assert.True(all.HasItemsWithoutBrand);
        var emu = all.Items.Single(i => i.Sku == "E31B-EMU-W");
        Assert.Equal("Paints", emu.CategoryName);
        Assert.Equal("Synthetic Colours", emu.BrandName);
        Assert.Null(all.Items.Single(i => i.Sku == "E31B-PUT-40").BrandName);

        var paintsOnly = await Ask(categoryId: paints.Id);
        Assert.Equal(2, paintsOnly.TotalCount);
        Assert.Equal(2, paintsOnly.Categories.Count);          // the lists do not shrink with the filter

        var synthOnly = await Ask(brandId: synth.Id);
        Assert.Equal("E31B-EMU-W", Assert.Single(synthOnly.Items).Sku);
        Assert.Equal(4m, synthOnly.Items[0].QuantityHere);      // all stock is at the main place until moved

        var noBrand = await Ask(noBrand: true);
        Assert.Equal("E31B-PUT-40", Assert.Single(noBrand.Items).Sku);

        var none = await Ask(categoryId: putty.Id, brandId: synth.Id);
        Assert.Equal(0, none.TotalCount);
    }
}
