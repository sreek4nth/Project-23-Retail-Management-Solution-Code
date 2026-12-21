using BoutiquePOS.Application.Features.Inventory.GetCurrentStock;
using BoutiquePOS.Application.Features.ProductVariants.GetAll;
using BoutiquePOS.Application.Features.ProductVariants.GetById;
using BoutiquePOS.Application.Features.ProductVariants.Update;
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

// W2 slice 3 (GAP-W1-024, sir's W2 item 5): cost price is restricted on the server.
// Owners see cost; staff only with an active ViewCost grant on an active shop. Others get
// no cost in the response (null), and cannot change it.
public class W2_CostVisibility_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(User u) { UserId = u.Id; Role = u.Role.ToString(); }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private static string Cs()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1",
            new NpgsqlConnectionStringBuilder(cs).Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return cs!;
    }

    [PostgreSqlC1Fact]
    public async Task Cost_is_returned_only_to_owner_and_ViewCost_staff_and_only_they_can_change_it()
    {
        var tenant = new TenantContext();
        var tid = Guid.NewGuid();
        tenant.SetTenant(tid, "w2-cost-" + tid.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        User NewUser(UserRole role) => new()
        {
            TenantId = tid, Email = $"{role}-{Guid.NewGuid():N}@demo.test".ToLowerInvariant(),
            PasswordHash = "x", FullName = "Demo " + role, Role = role, IsActive = true,
        };
        var owner = NewUser(UserRole.BoutiqueOwner);
        var cashier = NewUser(UserRole.Cashier);            // no grant
        var costManager = NewUser(UserRole.StoreManager);   // ViewCost on an active shop
        var closedShopManager = NewUser(UserRole.StoreManager); // ViewCost only on an inactive shop
        db.Users.AddRange(owner, cashier, costManager, closedShopManager);

        var entity = new LegalEntity { TenantId = tid, Name = "Demo Paints Pvt Ltd" };
        var open = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Main shop" };
        var closed = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S9", Name = "Old shop", IsActive = false };
        db.LegalEntities.Add(entity);
        db.Shops.AddRange(open, closed);
        db.UserShopGrants.AddRange(
            new UserShopGrant { TenantId = tid, UserId = costManager.Id, ShopId = open.Id, Capability = ShopCapability.ViewCost, GrantedByUserId = owner.Id },
            new UserShopGrant { TenantId = tid, UserId = closedShopManager.Id, ShopId = closed.Id, Capability = ShopCapability.ViewCost, GrantedByUserId = owner.Id },
            new UserShopGrant { TenantId = tid, UserId = cashier.Id, ShopId = open.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.Id });

        var category = new Category { TenantId = tid, Name = "Paints" };
        var product = new Product
        {
            TenantId = tid, Name = "Interior emulsion 20 L", ProductCode = "PC-EMU20", HsnCode = "3209",
            CategoryId = category.Id, GstRate = 18m, IsTaxInclusive = true, IsActive = true,
        };
        var variant = new ProductVariant
        {
            TenantId = tid, ProductId = product.Id, Sku = "EMU-20L-WHT", CostPrice = 1800m, SellingPrice = 2400m, IsActive = true,
        };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 5, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        async Task<decimal?> ListCost(User u) =>
            (await new ProductVariant_GetAll_Handler(db, tenant, new As(u))
                .Handle(new ProductVariant_GetAll_Query { ProductId = product.Id }, default)).Data!.Single().CostPrice;
        async Task<decimal?> OneCost(User u) =>
            (await new ProductVariant_GetById_Handler(db, tenant, new As(u))
                .Handle(new ProductVariant_GetById_Query { ProductId = product.Id, VariantId = variant.Id }, default)).Data!.CostPrice;
        async Task<GetCurrentStock_Response> Stock(User u) =>
            (await new GetCurrentStock_Handler(db, tenant, new As(u))
                .Handle(new GetCurrentStock_Query { ProductVariantId = variant.Id }, default)).Data!.Single();

        Assert.Equal(1800m, await ListCost(owner));
        Assert.Equal(1800m, await OneCost(costManager));
        Assert.Null(await ListCost(cashier));
        Assert.Null(await OneCost(cashier));
        Assert.Null(await ListCost(closedShopManager));

        var cashierStock = await Stock(cashier);
        Assert.Null(cashierStock.CostPrice);
        Assert.Null(cashierStock.InventoryValue);
        Assert.Equal(5m, cashierStock.QuantityOnHand);
        Assert.Equal(9000m, (await Stock(owner)).InventoryValue);

        ProductVariant_Update_Command Edit(decimal? cost, decimal selling) => new()
        {
            ProductId = product.Id, VariantId = variant.Id, Sku = "EMU-20L-WHT", Size = "20L", Color = "White",
            CostPrice = cost, SellingPrice = selling,
        };

        // A manager without ViewCost cannot set a cost...
        var refused = await new ProductVariant_Update_Handler(db, tenant, new As(closedShopManager)).Handle(Edit(1500m, 2400m), default);
        Assert.Equal("cost_forbidden", refused.Code);
        // ...but can edit other fields; leaving cost out keeps it, and the response leaves it out too.
        var kept = await new ProductVariant_Update_Handler(db, tenant, new As(closedShopManager)).Handle(Edit(null, 2450m), default);
        Assert.True(kept.IsSuccess, kept.Error);
        Assert.Null(kept.Data!.CostPrice);
        Assert.Equal(1800m, (await db.ProductVariants.AsNoTracking().SingleAsync(v => v.Id == variant.Id)).CostPrice);

        // A user who may see cost can change it.
        var changed = await new ProductVariant_Update_Handler(db, tenant, new As(costManager)).Handle(Edit(1750m, 2450m), default);
        Assert.True(changed.IsSuccess, changed.Error);
        Assert.Equal(1750m, changed.Data!.CostPrice);
        Assert.Equal(1750m, (await db.ProductVariants.AsNoTracking().SingleAsync(v => v.Id == variant.Id)).CostPrice);
    }
}
