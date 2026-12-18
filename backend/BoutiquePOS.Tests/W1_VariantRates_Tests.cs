using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Rates;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W1 slice 7a: five selling rates per item, with change history (names and precedence: DEC-03).
public class W1_VariantRates_Tests
{
    private static VariantRates_Set_Command Cmd(params (int Slot, decimal? Price)[] rates) => new()
    {
        Rates = rates.Select(r => new VariantRateDto { Slot = r.Slot, Price = r.Price }).ToList(),
    };

    [Fact]
    public void Rate_rules()
    {
        var v = new VariantRates_Set_Validator();
        Assert.True(v.Validate(Cmd((1, 100m), (2, 0m), (5, null))).IsValid);
        Assert.False(v.Validate(Cmd((6, 100m))).IsValid);          // slot 6
        Assert.False(v.Validate(Cmd((1, 100m), (1, 90m))).IsValid); // same slot twice
        Assert.False(v.Validate(Cmd((1, -1m))).IsValid);            // negative
        Assert.False(v.Validate(Cmd((1, 10.005m))).IsValid);        // 3 decimals
    }

    [Fact]
    public void Five_rate_names_are_company_settings_with_neutral_defaults()
    {
        for (var slot = 1; slot <= 5; slot++)
        {
            var def = SettingRegistry.Default.Find($"catalog.rate_name_{slot}")!;
            Assert.Equal($"Rate {slot}", def.DefaultValue);
            Assert.Equal(new[] { BoutiquePOS.Domain.Entities.Settings.ConfigLevel.Group }, def.AllowedLevels);
        }
    }

    private sealed class TestUser : ICurrentUserContext
    {
        public Guid UserId { get; set; } = Guid.NewGuid();
        public Guid TenantId { get; set; }
        public string Email => "manager@test";
        public string Role => "StoreManager";
    }

    private sealed record World(BoutiqueDbContext Db, TenantContext Tenant, Guid TenantId, Guid ProductId, Guid VariantId, TestUser User);

    private static async Task WithWorld(Func<World, Task> test)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);

        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "w1-rate-" + tenantId.ToString("N")[..8]);
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var category = new Category { TenantId = tenantId, Name = "Paints" };
        var product = new Product { TenantId = tenantId, CategoryId = category.Id, Name = "Primer", ProductCode = "PR1", GstRate = 18m };
        var variant = new ProductVariant { TenantId = tenantId, ProductId = product.Id, Sku = "PR1-1L", CostPrice = 50m, SellingPrice = 80m };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();

        await test(new World(db, tenant, tenantId, product.Id, variant.Id, new TestUser { TenantId = tenantId }));
    }

    private static Task<Result<List<VariantRateDto>>> Set(World w, params (int Slot, decimal? Price)[] rates)
    {
        var cmd = Cmd(rates);
        cmd.ProductId = w.ProductId;
        cmd.VariantId = w.VariantId;
        return new VariantRates_Set_Handler(w.Db, w.Tenant, w.User).Handle(cmd, default);
    }

    private static async Task<List<VariantRateChangeDto>> History(World w) =>
        (await new VariantRates_History_Handler(w.Db, w.Tenant)
            .Handle(new VariantRates_History_Query { ProductId = w.ProductId, VariantId = w.VariantId }, default)).Data!;

    [PostgreSqlC1Fact]
    public Task Rates_are_saved_per_slot_and_selling_price_is_unchanged() => WithWorld(async w =>
    {
        var saved = await Set(w, (1, 100m), (3, 92.5m));
        Assert.True(saved.IsSuccess, saved.Error);
        Assert.Equal(new decimal?[] { 100m, null, 92.5m, null, null }, saved.Data!.Select(r => r.Price));

        var variant = await w.Db.ProductVariants.AsNoTracking().SingleAsync(v => v.Id == w.VariantId);
        Assert.Equal(80m, variant.SellingPrice);
    });

    [PostgreSqlC1Fact]
    public Task Every_change_is_kept_in_history_and_unchanged_rates_add_none() => WithWorld(async w =>
    {
        await Set(w, (1, 100m), (2, 95m));
        await Set(w, (1, 110m), (2, 95m)); // slot 2 unchanged
        await Set(w, (2, null));           // slot 2 removed

        var rates = (await new VariantRates_Get_Handler(w.Db, w.Tenant)
            .Handle(new VariantRates_Get_Query { ProductId = w.ProductId, VariantId = w.VariantId }, default)).Data!;
        Assert.Equal(new decimal?[] { 110m, null, null, null, null }, rates.Select(r => r.Price));

        var history = await History(w);
        Assert.Equal(4, history.Count);
        Assert.Contains(history, h => h.Slot == 1 && h.OldPrice == null && h.NewPrice == 100m);
        Assert.Contains(history, h => h.Slot == 1 && h.OldPrice == 100m && h.NewPrice == 110m);
        Assert.Contains(history, h => h.Slot == 2 && h.OldPrice == 95m && h.NewPrice == null);
        Assert.All(history, h => Assert.Equal(w.User.UserId, h.ChangedByUserId));
    });

    [PostgreSqlC1Fact]
    public Task Another_company_or_product_cannot_read_or_change_rates() => WithWorld(async w =>
    {
        await Set(w, (1, 100m));

        var other = new TenantContext();
        other.SetTenant(Guid.NewGuid(), "w1-rate-other");
        var read = await new VariantRates_Get_Handler(w.Db, other)
            .Handle(new VariantRates_Get_Query { ProductId = w.ProductId, VariantId = w.VariantId }, default);
        Assert.Equal("NOT_FOUND", read.Code);

        var wrongProduct = Cmd((1, 1m));
        wrongProduct.ProductId = Guid.NewGuid();
        wrongProduct.VariantId = w.VariantId;
        Assert.Equal("NOT_FOUND", (await new VariantRates_Set_Handler(w.Db, w.Tenant, w.User).Handle(wrongProduct, default)).Code);
        Assert.Equal(100m, (await w.Db.VariantRates.AsNoTracking().SingleAsync()).Price);
    });

    [PostgreSqlC1Fact]
    public Task Database_refuses_a_slot_outside_1_to_5() => WithWorld(async w =>
    {
        w.Db.VariantRates.Add(new VariantRate { ProductVariantId = w.VariantId, Slot = 6, Price = 1m });
        await Assert.ThrowsAsync<DbUpdateException>(() => w.Db.SaveChangesAsync());
    });
}
