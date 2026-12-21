using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Estimates;
using BoutiquePOS.Application.Features.GstInvoice.Get;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Tax;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W2 slice 9 (NR-21; check W2-04): reprinting a saved estimate or a posted invoice shows the same
// issuer, lines, rates and totals as when it was made - also after prices change - and changes no
// stock, sale or ledger. A user who cannot see the shop's records cannot open the estimate.
public class W2_Reprint_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static async Task<(int Ledger, int Sales, decimal Stock)> EffectsAsync(BoutiqueDbContext db, Guid variantId) => (
        await db.InventoryLedger.AsNoTracking().CountAsync(),
        await db.Sales.AsNoTracking().CountAsync(),
        await db.InventoryStocks.AsNoTracking().Where(s => s.ProductVariantId == variantId).SumAsync(s => s.QuantityOnHand));

    // Business with GST settings and one item (rate 2 = 230); optionally two shops.
    private static async Task<(TenantContext Tenant, As Owner, ProductVariant Variant, Guid? ShopA, Guid? ShopB)> SeedAsync(
        BoutiqueDbContext db, TenantContext tenant, bool withShops)
    {
        var tid = tenant.TenantId;
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        db.GstConfigurations.Add(new GstConfiguration { TenantId = tid, GstRegistrationNumber = "29ABCDE1234F1Z5", LegalBusinessName = "Demo Paints Pvt Ltd", IsActive = true, CreatedByUserId = owner.UserId });
        Guid? shopA = null, shopB = null;
        if (withShops)
        {
            var entity = new LegalEntity { TenantId = tid, Name = "Demo Paints Pvt Ltd" };
            var a = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S1", Name = "Main shop" };
            var b = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "S2", Name = "Town shop" };
            db.LegalEntities.Add(entity);
            db.Shops.AddRange(a, b);
            (shopA, shopB) = (a.Id, b.Id);
        }
        var category = new Category { TenantId = tid, Name = "Paints" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Paint brush 4 inch", ProductCode = "BRUSH", HsnCode = "9603", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "BRUSH-4", CostPrice = 150m, SellingPrice = 250m, IsActive = true };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.VariantRates.Add(new VariantRate { TenantId = tid, ProductVariantId = variant.Id, Slot = 2, Price = 230m });
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        return (tenant, owner, variant, shopA, shopB);
    }

    private static TenantContext NewTenant(string label)
    {
        var tid = Guid.NewGuid();
        var t = new TenantContext();
        t.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        return t;
    }

    [PostgreSqlC1Fact]
    public async Task Estimate_document_is_stable_has_no_effect_and_is_refused_to_another_shop()
    {
        var options = Options();
        var tenant = NewTenant("w2-print-est");
        await using var db = new BoutiqueDbContext(options, tenant);
        var (_, owner, variant, shopA, shopB) = await SeedAsync(db, tenant, withShops: true);

        var saved = await new SaveEstimate_Handler(db, tenant, owner).Handle(new SaveEstimate_Command
        {
            ShopId = shopA, CustomerName = "Demo customer",
            Lines = new List<EstimateLineInput> { new() { ProductVariantId = variant.Id, Quantity = 3m, RateSlot = 2 } },
        }, default);
        Assert.True(saved.IsSuccess, saved.Error);
        var query = new GetEstimate_Query { EstimateId = saved.Data!.EstimateId };

        db.ChangeTracker.Clear();
        var first = await new GetEstimate_Handler(db, tenant, owner).Handle(query, default);
        Assert.Equal(("Demo Paints Pvt Ltd", "29ABCDE1234F1Z5", "S1 – Main shop"), (first.Data!.SellerName, first.Data.SellerGstin, first.Data.ShopLabel));
        Assert.Equal((230m, 690m), (first.Data.Lines[0].UnitPrice, first.Data.GrandTotal));
        var before = await EffectsAsync(db, variant.Id);

        // Prices change; the reprint still shows what was quoted, and nothing else moves.
        (await db.VariantRates.SingleAsync(r => r.ProductVariantId == variant.Id)).Price = 260m;
        (await db.ProductVariants.SingleAsync(v => v.Id == variant.Id)).SellingPrice = 300m;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var again = await new GetEstimate_Handler(db, tenant, owner).Handle(query, default);
        Assert.Equal((230m, 690m, first.Data.Version), (again.Data!.Lines[0].UnitPrice, again.Data.GrandTotal, again.Data.Version));
        Assert.Equal(before, await EffectsAsync(db, variant.Id));

        // A cashier of the other shop cannot open it.
        var townCashier = new As(Guid.NewGuid(), "Cashier");
        db.Users.Add(new User { Id = townCashier.UserId, TenantId = tenant.TenantId, Email = $"town-{tenant.TenantId:N}@demo.test", PasswordHash = "x", FullName = "Town Cashier", Role = UserRole.Cashier, IsActive = true });
        db.UserShopGrants.Add(new UserShopGrant { TenantId = tenant.TenantId, UserId = townCashier.UserId, ShopId = shopB!.Value, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId });
        await db.SaveChangesAsync();
        var denied = await new GetEstimate_Handler(db, tenant, townCashier).Handle(query, default);
        Assert.Equal(EstimateErrors.NotFound, denied.Code);
    }

    [PostgreSqlC1Fact]
    public async Task Invoice_reprint_matches_the_posted_invoice_and_has_no_effect()
    {
        var options = Options();
        var tenant = NewTenant("w2-print-inv");
        await using var db = new BoutiqueDbContext(options, tenant);
        var (_, owner, variant, _, _) = await SeedAsync(db, tenant, withShops: false);

        var sale = await new CompleteSale_Handler(db, tenant, owner, new InvoiceNumberGenerator(db, tenant),
                new AuditLogService(db, tenant, owner, new HttpContextAccessor()), new StoreCreditService(db))
            .Handle(new CompleteSale_Command
            {
                OperationKey = "w2-print-" + Guid.NewGuid().ToString("N")[..12],
                Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variant.Id, Quantity = 2m, RateSlot = 2 } },
                Payments = new List<CompleteSalePaymentInput>
                {
                    new() { PaymentMode = PaymentMode.UPI, Amount = 460m, ReferenceNumber = "UPI-PRINT-1", Operator = "Demo cashier" },
                },
            }, default);
        Assert.True(sale.IsSuccess, sale.Error);

        db.ChangeTracker.Clear();
        var query = new GetGstInvoice_Query { SaleId = sale.Data!.SaleId };
        var first = await new GetGstInvoice_Handler(db, tenant, owner).Handle(query, default);
        Assert.True(first.IsSuccess, first.Error);
        var before = await EffectsAsync(db, variant.Id);

        (await db.VariantRates.SingleAsync(r => r.ProductVariantId == variant.Id)).Price = 260m;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var again = await new GetGstInvoice_Handler(db, tenant, owner).Handle(query, default);
        Assert.Equal(
            (first.Data!.InvoiceNumber, first.Data.LegalBusinessName, first.Data.SupplierGstin, first.Data.GrandTotal, first.Data.TotalGst, first.Data.Items[0].UnitPrice),
            (again.Data!.InvoiceNumber, again.Data.LegalBusinessName, again.Data.SupplierGstin, again.Data.GrandTotal, again.Data.TotalGst, again.Data.Items[0].UnitPrice));
        Assert.Equal(460m, again.Data.GrandTotal);
        Assert.Equal(before, await EffectsAsync(db, variant.Id));
    }
}
