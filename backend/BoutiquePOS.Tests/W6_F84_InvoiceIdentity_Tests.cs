using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.GstInvoice.Get;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Application.Features.Shifts.OpenShift;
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

// W6 F-84 (cross-track finding from P24): a bill carries the name and GSTIN of the legal entity of the shop
// that bills it. The main entity keeps the GST settings page (today's behaviour). Another entity uses its own
// GSTIN, and billing there is refused while it has none. Saved bills keep their details when an entity is
// changed later. The owner can set an entity's name and GSTIN (audited). All data is SYNTHETIC.
public class W6_F84_InvoiceIdentity_Tests
{
    private sealed class TestUser : ICurrentUserContext
    {
        public Guid UserId { get; init; }
        public string Role { get; init; } = "Cashier";
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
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

    private static TestUser As(User u) => new() { UserId = u.Id, Role = u.Role.ToString() };

    [PostgreSqlC1Fact]
    public async Task Each_shop_bills_under_its_own_entity_and_saved_bills_keep_their_details()
    {
        var tid = Guid.NewGuid();
        var sfx = tid.ToString("N")[..6].ToUpperInvariant();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w6-f84-" + sfx.ToLowerInvariant());
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        User NewUser(UserRole role) => new()
        {
            TenantId = tid, Email = $"{role.ToString().ToLowerInvariant()}-{Guid.NewGuid():N}@demo.test", PasswordHash = "x",
            FullName = "Demo " + role, Role = role, IsActive = true,
        };
        var owner = NewUser(UserRole.BoutiqueOwner);
        var cashierA = NewUser(UserRole.Cashier);
        var cashierB = NewUser(UserRole.Cashier);
        db.Users.AddRange(owner, cashierA, cashierB);

        var entityA = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd", Gstin = "32AAAAA" + sfx + "1Z5"[..2] };
        var entityB = new LegalEntity { TenantId = tid, Name = "Synthetic Paints B Traders" };   // no GSTIN yet
        var shopA = new Shop { TenantId = tid, LegalEntityId = entityA.Id, Code = "S1", Name = "Main shop" };       // main shop
        var shopB = new Shop { TenantId = tid, LegalEntityId = entityB.Id, Code = "S2", Name = "Second shop" };
        var counterA = new Counter { TenantId = tid, ShopId = shopA.Id, Code = "C1", Name = "Counter 1" };
        var counterB = new Counter { TenantId = tid, ShopId = shopB.Id, Code = "C1", Name = "Counter 1" };
        db.LegalEntities.AddRange(entityA, entityB);
        db.Shops.AddRange(shopA, shopB);
        db.Counters.AddRange(counterA, counterB);
        db.UserShopGrants.AddRange(
            new UserShopGrant { TenantId = tid, UserId = cashierA.Id, ShopId = shopA.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.Id },
            new UserShopGrant { TenantId = tid, UserId = cashierB.Id, ShopId = shopB.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.Id });
        db.GstConfigurations.Add(new GstConfiguration
        {
            TenantId = tid, GstRegistrationNumber = "32SETTINGS" + sfx[..5], LegalBusinessName = "Synthetic Settings Name " + sfx,
            DefaultGstType = GstType.Intrastate, IsActive = true, CreatedByUserId = owner.Id,
        });
        var category = new Category { TenantId = tid, Name = "Synthetic paints " + sfx };
        var product = new Product
        {
            TenantId = tid, Name = "Synthetic brush", ProductCode = "SYN-F84-" + sfx, HsnCode = "9603",
            CategoryId = category.Id, GstRate = 18m, IsTaxInclusive = true, IsActive = true,
        };
        var brush = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SYN-F84-" + sfx, SellingPrice = 250m, IsActive = true };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(brush);
        db.InventoryStocks.Add(new InventoryStock { TenantId = tid, ProductVariantId = brush.Id, QuantityOnHand = 20, LastUpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        foreach (var (user, shop, counter) in new[] { (cashierA, shopA.Id, counterA.Id), (cashierB, shopB.Id, counterB.Id) })
        {
            var opened = await new OpenShift_Handler(db, tenant, As(user), new NoAudit())
                .Handle(new OpenShift_Command { OpeningFloat = 0m, ShopId = shop, CounterId = counter }, default);
            Assert.True(opened.IsSuccess, opened.Error);
        }

        CompleteSale_Handler Sale(User actor) => new(db, tenant, As(actor), new InvoiceNumberGenerator(db, tenant),
            new AuditLogService(db, tenant, As(actor), new HttpContextAccessor()), new StoreCreditService(db));
        CompleteSale_Command OneBrush() => new()
        {
            Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = brush.Id, Quantity = 1 } },
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.UPI, Amount = 250m, ReferenceNumber = "UPI-" + Guid.NewGuid().ToString("N")[..8], Operator = "Demo cashier" },
            },
        };
        async Task<BoutiquePOS.Domain.Entities.Billing.Invoice> InvoiceOf(Guid saleId)
        {
            db.ChangeTracker.Clear();
            return await db.Invoices.AsNoTracking().SingleAsync(i => i.SaleId == saleId);
        }

        // Main shop: the GST settings page, as before.
        var billA = await Sale(cashierA).Handle(OneBrush(), default);
        Assert.True(billA.IsSuccess, billA.Error);
        var invA = await InvoiceOf(billA.Data!.SaleId);
        Assert.Equal("32SETTINGS" + sfx[..5], invA.SupplierGstinSnapshot);
        Assert.Equal("Synthetic Settings Name " + sfx, invA.LegalBusinessNameSnapshot);

        // Shop of entity B, which has no GSTIN: refused, nothing posted, stock unchanged.
        var refused = await Sale(cashierB).Handle(OneBrush(), default);
        Assert.False(refused.IsSuccess);
        Assert.Equal(InvoiceIdentity.GstinMissing, refused.Code);
        Assert.Contains("Synthetic Paints B Traders", refused.Error);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Sales.CountAsync(s => s.TenantId == tid && s.ShopId == shopB.Id));
        Assert.Equal(19m, (await db.InventoryStocks.AsNoTracking().SingleAsync(s => s.ProductVariantId == brush.Id)).QuantityOnHand);

        // The owner adds entity B's GSTIN (audited); the next bill there carries entity B's details.
        var update = new UpdateLegalEntity_Handler(db, tenant, new AuditLogService(db, tenant, As(owner), new HttpContextAccessor()));
        var gstinB = "32BBBBB" + sfx + "Z9";
        var set = await update.Handle(new UpdateLegalEntity_Command { LegalEntityId = entityB.Id, Name = "Synthetic Paints B Traders", Gstin = gstinB.ToLowerInvariant() }, default);
        Assert.True(set.IsSuccess, set.Error);
        var billB = await Sale(cashierB).Handle(OneBrush(), default);
        Assert.True(billB.IsSuccess, billB.Error);
        var invB = await InvoiceOf(billB.Data!.SaleId);
        Assert.Equal(gstinB, invB.SupplierGstinSnapshot);
        Assert.Equal("Synthetic Paints B Traders", invB.LegalBusinessNameSnapshot);
        var printed = await new GetGstInvoice_Handler(db, tenant, As(owner)).Handle(new GetGstInvoice_Query { SaleId = billB.Data.SaleId }, default);
        Assert.True(printed.IsSuccess, printed.Error);
        Assert.Equal(gstinB, printed.Data!.SupplierGstin);
        Assert.Equal("Synthetic Paints B Traders", printed.Data.LegalBusinessName);

        // A later change of entity B does not touch the bill already made.
        var renamed = await update.Handle(new UpdateLegalEntity_Command { LegalEntityId = entityB.Id, Name = "Synthetic Paints B Renamed", Gstin = "32CCCCC" + sfx + "Z1" }, default);
        Assert.True(renamed.IsSuccess, renamed.Error);
        var invBAfter = await InvoiceOf(billB.Data.SaleId);
        Assert.Equal(gstinB, invBAfter.SupplierGstinSnapshot);
        Assert.Equal("Synthetic Paints B Traders", invBAfter.LegalBusinessNameSnapshot);
        Assert.Equal("32SETTINGS" + sfx[..5], (await InvoiceOf(billA.Data.SaleId)).SupplierGstinSnapshot);
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.TenantId == tid && a.Action == AuditAction.LegalEntityChanged && a.EntityId == entityB.Id));
    }

    [PostgreSqlC1Fact]
    public async Task Entity_details_are_checked_before_saving()
    {
        var validator = new UpdateLegalEntity_Validator();
        Assert.False(validator.Validate(new UpdateLegalEntity_Command { LegalEntityId = Guid.NewGuid(), Name = "Synthetic", Gstin = "12345" }).IsValid);
        Assert.False(validator.Validate(new UpdateLegalEntity_Command { LegalEntityId = Guid.NewGuid(), Name = " ", Gstin = null }).IsValid);
        Assert.True(validator.Validate(new UpdateLegalEntity_Command { LegalEntityId = Guid.NewGuid(), Name = "Synthetic", Gstin = null }).IsValid);

        var tid = Guid.NewGuid();
        var sfx = tid.ToString("N")[..6].ToUpperInvariant();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w6-f84b-" + sfx.ToLowerInvariant());
        await using var db = new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(Cs()).Options, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var one = new LegalEntity { TenantId = tid, Name = "Synthetic One", Gstin = "32ONEON" + sfx + "Z1" };
        var two = new LegalEntity { TenantId = tid, Name = "Synthetic Two" };
        db.LegalEntities.AddRange(one, two);
        await db.SaveChangesAsync();
        var update = new UpdateLegalEntity_Handler(db, tenant, new NoAudit());

        var sameGstin = await update.Handle(new UpdateLegalEntity_Command { LegalEntityId = two.Id, Name = "Synthetic Two", Gstin = one.Gstin }, default);
        Assert.Equal("DUPLICATE", sameGstin.Code);
        var sameName = await update.Handle(new UpdateLegalEntity_Command { LegalEntityId = two.Id, Name = "Synthetic One", Gstin = null }, default);
        Assert.Equal("DUPLICATE", sameName.Code);
        var missing = await update.Handle(new UpdateLegalEntity_Command { LegalEntityId = Guid.NewGuid(), Name = "Synthetic", Gstin = null }, default);
        Assert.Equal("NOT_FOUND", missing.Code);
    }
}
