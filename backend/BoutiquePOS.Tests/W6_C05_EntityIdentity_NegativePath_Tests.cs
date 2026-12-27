using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Estimates;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Estimates;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Tax;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W6-C05 (W6 review, F-84 / GAP-W6-004): negative paths of the invoice identity. An invalid or unresolved
// shop or entity must never give a bill (or an estimate's issuer) another entity's GSTIN; the valid paths
// keep their behaviour: no shops = GST settings (C4), main entity = GST settings, other entity = its own.
// Bill posting, refusal before posting and saved-bill preservation are in W6_F84_InvoiceIdentity_Tests.
// All data is SYNTHETIC.
public class W6_C05_EntityIdentity_NegativePath_Tests
{
    private sealed class TestUser : ICurrentUserContext
    {
        public Guid UserId { get; init; }
        public string Role { get; init; } = "BoutiqueOwner";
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

    private static (TenantContext Tenant, BoutiqueDbContext Db, Guid TenantId, string Sfx) NewTenant(string slug)
    {
        var tid = Guid.NewGuid();
        var sfx = tid.ToString("N")[..6].ToUpperInvariant();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, slug + "-" + sfx.ToLowerInvariant());
        return (tenant, new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant), tid, sfx);
    }

    [PostgreSqlC1Fact]
    public async Task Unresolved_shop_or_entity_is_refused_and_never_falls_back_to_another_gstin()
    {
        var (tenant, db, tid, sfx) = NewTenant("w6-c05");
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();

        var owner = new User { TenantId = tid, Email = $"owner-{Guid.NewGuid():N}@demo.test", PasswordHash = "x", FullName = "Demo owner", Role = UserRole.BoutiqueOwner, IsActive = true };
        db.Users.Add(owner);
        var main = new LegalEntity { TenantId = tid, Name = "Synthetic Main " + sfx, Gstin = "32MAINE" + sfx + "Z1" };
        var second = new LegalEntity { TenantId = tid, Name = "Synthetic Second " + sfx, Gstin = "32SECON" + sfx + "Z2" };
        var third = new LegalEntity { TenantId = tid, Name = "Synthetic Third " + sfx };   // no GSTIN
        var shopMain = new Shop { TenantId = tid, LegalEntityId = main.Id, Code = "S1", Name = "Main shop" };
        var shopSecond = new Shop { TenantId = tid, LegalEntityId = second.Id, Code = "S2", Name = "Second shop" };
        var shopThird = new Shop { TenantId = tid, LegalEntityId = third.Id, Code = "S3", Name = "Third shop" };
        var shopInactive = new Shop { TenantId = tid, LegalEntityId = second.Id, Code = "S4", Name = "Closed shop", IsActive = false };
        db.LegalEntities.AddRange(main, second, third);
        db.Shops.AddRange(shopMain, shopSecond, shopThird, shopInactive);
        var settingsGstin = "32SETTI" + sfx + "Z0";
        db.GstConfigurations.Add(new GstConfiguration
        {
            TenantId = tid, GstRegistrationNumber = settingsGstin, LegalBusinessName = "Synthetic Settings " + sfx,
            DefaultGstType = GstType.Intrastate, IsActive = true, CreatedByUserId = owner.Id,
        });
        // A shop of another group, with its own entity: never resolvable from this group.
        var otherTid = Guid.NewGuid();
        db.Tenants.Add(new Tenant { Id = otherTid, Name = "W6-C05 other " + sfx, Slug = "w6-c05-other-" + sfx.ToLowerInvariant(), IsActive = true });
        var otherEntity = new LegalEntity { TenantId = otherTid, Name = "Synthetic Other " + sfx, Gstin = "32OTHER" + sfx + "Z9" };
        var otherShop = new Shop { TenantId = otherTid, LegalEntityId = otherEntity.Id, Code = "X1", Name = "Other group shop" };
        db.LegalEntities.Add(otherEntity);
        db.Shops.Add(otherShop);
        await db.SaveChangesAsync();

        async Task<(InvoiceIdentity.Identity? Id, string? Error, string? Code)> For(Guid? shop) =>
            await InvoiceIdentity.ForShopAsync(db, tid, shop, default);

        // Valid paths keep their behaviour.
        var m = await For(shopMain.Id);
        Assert.Equal(settingsGstin, m.Id!.Gstin);                       // main entity = GST settings (today's behaviour)
        Assert.Equal(main.Id, m.Id.LegalEntityId);
        var s2 = await For(shopSecond.Id);
        Assert.Equal(second.Gstin, s2.Id!.Gstin);                        // other entity = its own GSTIN
        Assert.Equal("Synthetic Second " + sfx, s2.Id.SellerName);
        var inactive = await For(shopInactive.Id);
        Assert.Equal(second.Gstin, inactive.Id!.Gstin);                  // a closed shop still belongs to its entity
        var noShop = await For(null);
        Assert.Equal(settingsGstin, noShop.Id!.Gstin);                   // no shop on the record = main shop's books

        // Missing GSTIN: refused, nothing borrowed.
        var t3 = await For(shopThird.Id);
        Assert.Null(t3.Id);
        Assert.Equal(InvoiceIdentity.GstinMissing, t3.Code);

        // Unresolved shop (unknown id, or a shop of another group): refused, no fallback to the GST settings.
        foreach (var unknown in new[] { Guid.NewGuid(), otherShop.Id })
        {
            var r = await For(unknown);
            Assert.Null(r.Id);
            Assert.Equal(InvoiceIdentity.Unresolved, r.Code);
            Assert.False(string.IsNullOrWhiteSpace(r.Error));
        }

        // No result anywhere carries a GSTIN that is not the entity's own (or the settings row for the main entity).
        foreach (var (shop, allowed) in new (Guid?, string?)[] { (shopMain.Id, settingsGstin), (shopSecond.Id, second.Gstin), (shopInactive.Id, second.Gstin), (null, settingsGstin) })
            Assert.Equal(allowed, (await For(shop)).Id!.Gstin);
    }

    [PostgreSqlC1Fact]
    public async Task Main_entity_without_settings_uses_its_own_details_and_single_store_keeps_c4_behaviour()
    {
        // Shops set up, no GST settings row: the main entity's own name and GSTIN; another entity still its own.
        var (_, db, tid, sfx) = NewTenant("w6-c05b");
        await using (db)
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var main = new LegalEntity { TenantId = tid, Name = "Synthetic Main " + sfx, Gstin = "32MAINE" + sfx + "Z1" };
            var second = new LegalEntity { TenantId = tid, Name = "Synthetic Second " + sfx, Gstin = "32SECON" + sfx + "Z2" };
            var shopMain = new Shop { TenantId = tid, LegalEntityId = main.Id, Code = "S1", Name = "Main shop" };
            var shopSecond = new Shop { TenantId = tid, LegalEntityId = second.Id, Code = "S2", Name = "Second shop" };
            db.LegalEntities.AddRange(main, second);
            db.Shops.AddRange(shopMain, shopSecond);
            await db.SaveChangesAsync();
            var m = await InvoiceIdentity.ForShopAsync(db, tid, shopMain.Id, default);
            Assert.Equal(main.Gstin, m.Identity!.Gstin);
            Assert.Equal(main.Name, m.Identity.SellerName);
            var s = await InvoiceIdentity.ForShopAsync(db, tid, shopSecond.Id, default);
            Assert.Equal(second.Gstin, s.Identity!.Gstin);
        }

        // No shops at all (single store, C4): the GST settings row, whatever shop id a caller passes.
        var (_, db2, tid2, sfx2) = NewTenant("w6-c05c");
        await using (db2)
        await using (var tx2 = await db2.Database.BeginTransactionAsync())
        {
            var owner = new User { TenantId = tid2, Email = $"owner-{Guid.NewGuid():N}@demo.test", PasswordHash = "x", FullName = "Demo owner", Role = UserRole.BoutiqueOwner, IsActive = true };
            db2.Users.Add(owner);
            db2.GstConfigurations.Add(new GstConfiguration
            {
                TenantId = tid2, GstRegistrationNumber = "32SINGL" + sfx2 + "Z3", LegalBusinessName = "Synthetic Single " + sfx2,
                DefaultGstType = GstType.Intrastate, IsActive = true, CreatedByUserId = owner.Id,
            });
            await db2.SaveChangesAsync();
            var none = await InvoiceIdentity.ForShopAsync(db2, tid2, null, default);
            Assert.Equal("32SINGL" + sfx2 + "Z3", none.Identity!.Gstin);
            Assert.Null(none.Code);
        }
    }

    [PostgreSqlC1Fact]
    public async Task An_estimate_shows_its_shops_entity_as_issuer_and_no_issuer_when_unresolved()
    {
        var (tenant, db, tid, sfx) = NewTenant("w6-c05d");
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var owner = new User { TenantId = tid, Email = $"owner-{Guid.NewGuid():N}@demo.test", PasswordHash = "x", FullName = "Demo owner", Role = UserRole.BoutiqueOwner, IsActive = true };
        db.Users.Add(owner);
        var main = new LegalEntity { TenantId = tid, Name = "Synthetic Main " + sfx, Gstin = "32MAINE" + sfx + "Z1" };
        var second = new LegalEntity { TenantId = tid, Name = "Synthetic Second " + sfx, Gstin = "32SECON" + sfx + "Z2" };
        var third = new LegalEntity { TenantId = tid, Name = "Synthetic Third " + sfx };
        var shopMain = new Shop { TenantId = tid, LegalEntityId = main.Id, Code = "S1", Name = "Main shop" };
        var shopSecond = new Shop { TenantId = tid, LegalEntityId = second.Id, Code = "S2", Name = "Second shop" };
        var shopThird = new Shop { TenantId = tid, LegalEntityId = third.Id, Code = "S3", Name = "Third shop" };
        db.LegalEntities.AddRange(main, second, third);
        db.Shops.AddRange(shopMain, shopSecond, shopThird);
        Estimate Est(Guid shop, string n) => new() { TenantId = tid, EstimateNumber = $"EST-C05-{n}-{sfx}", ShopId = shop, CreatedByUserId = owner.Id };
        var e2 = Est(shopSecond.Id, "2");
        var e3 = Est(shopThird.Id, "3");
        db.Estimates.AddRange(e2, e3);
        await db.SaveChangesAsync();

        var get = new GetEstimate_Handler(db, tenant, new TestUser { UserId = owner.Id });
        var r2 = await get.Handle(new GetEstimate_Query { EstimateId = e2.Id }, default);
        Assert.True(r2.IsSuccess, r2.Error);
        Assert.Equal(second.Gstin, r2.Data!.SellerGstin);
        Assert.Equal(second.Name, r2.Data.SellerName);

        // Entity without GSTIN: no issuer shown (never the main entity's GSTIN).
        var r3 = await get.Handle(new GetEstimate_Query { EstimateId = e3.Id }, default);
        Assert.True(r3.IsSuccess, r3.Error);
        Assert.Null(r3.Data!.SellerGstin);
        Assert.Null(r3.Data.SellerName);
    }
}
