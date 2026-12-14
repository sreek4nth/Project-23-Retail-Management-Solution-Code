// C4 P0-5 (DEC-06 #2) regression tests: manual selling-price override requires a
// manager approval token bound to the overridden price; the sale is priced, taxed
// and recorded at the approved price; the catalogue price and an audit row are kept.

using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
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

public class C4_P0_5_PriceOverride_Tests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "Cashier";
    }

    private static (BoutiqueDbContext Db, TenantContext Tenant) NewDb()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        Assert.True(string.Equals("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database,
            StringComparison.OrdinalIgnoreCase), "Integration tests must use boutiquepos_c1.");
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "c4-p05po-" + tid.ToString("N")[..8]);
        return (new BoutiqueDbContext(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs!).Options, tenant), tenant);
    }

    private static async Task<Guid> SeedVariant(BoutiqueDbContext db, Guid tid, decimal price, decimal gstRate = 0m)
    {
        var cat = new Category { TenantId = tid, Name = "PO-" + Guid.NewGuid().ToString("N")[..6], IsActive = true };
        db.Categories.Add(cat);
        var prod = new Product
        {
            TenantId = tid, Name = "Override Widget", ProductCode = "PO-" + Guid.NewGuid().ToString("N")[..6],
            CategoryId = cat.Id, GstRate = gstRate, IsTaxInclusive = false, IsActive = true,
        };
        db.Products.Add(prod);
        var variant = new ProductVariant
        {
            TenantId = tid, ProductId = prod.Id, Sku = "PO-" + Guid.NewGuid().ToString("N")[..8],
            CostPrice = price / 2, SellingPrice = price, IsActive = true,
        };
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m, LastUpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return variant.Id;
    }

    private static async Task<Guid> SeedToken(BoutiqueDbContext db, Guid tid, Guid cashierId, string hash)
    {
        var token = new ApprovalToken
        {
            Purpose = ApprovalPurpose.SaleDiscount, ReferenceEntityType = "Sale", TenantId = tid,
            CashierUserId = cashierId, ManagerUserId = Guid.NewGuid(),
            IssuedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddSeconds(60), ApprovedPayloadHash = hash,
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();
        return token.Id;
    }

    private static string Hash(Guid variantId, decimal qty, decimal? overridePrice, decimal ackTotal) =>
        ApprovalPayloadHasher.ComputeHash(ApprovalPurpose.SaleDiscount,
            new[] { new ApprovalPayloadHasher.LineInput(variantId, qty, null, null, overridePrice) },
            null, null, ackTotal);

    private static async Task<CompleteSale_Handler> Handler(BoutiqueDbContext db, TenantContext tenant, TestUserContext user)
    {
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId);
        return new CompleteSale_Handler(db, tenant, user, new InvoiceNumberGenerator(db, tenant),
            new AuditLogService(db, tenant, user, new HttpContextAccessor()), new StoreCreditService(db));
    }

    private static CompleteSale_Command Cmd(Guid variantId, decimal? overridePrice, decimal total, Guid? tokenId) => new()
    {
        Items = new List<CompleteSaleLineInput> { new() { ProductVariantId = variantId, Quantity = 1, OverrideUnitPrice = overridePrice } },
        Payments = new List<CompleteSalePaymentInput>
        {
            new() { PaymentMode = PaymentMode.Cash, Amount = total, CashReceived = total, CashApplied = total, ChangeGiven = 0m },
        },
        AcknowledgedGrandTotal = total,
        ManagerApprovalTokenId = tokenId,
    };

    [PostgreSqlC1Fact]
    public async Task Override_WithoutApproval_IsRefused_NothingPosted()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();

        var r = await (await Handler(db, tenant, user)).Handle(Cmd(variantId, 80m, 80m, null), CancellationToken.None);

        Assert.False(r.IsSuccess);
        Assert.Equal("manager_approval_required", r.Code);
        Assert.Contains("price override", r.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await db.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == tenant.TenantId));
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Override_WithBoundApproval_PostsAtApprovedPrice_KeepsCataloguePrice_AndAudits()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();
        var tokenId = await SeedToken(db, tenant.TenantId, user.UserId, Hash(variantId, 1m, 80m, 80m));

        var r = await (await Handler(db, tenant, user)).Handle(Cmd(variantId, 80m, 80m, tokenId), CancellationToken.None);

        Assert.True(r.IsSuccess, r.Error);
        Assert.Equal(80m, r.Data!.GrandTotal);
        var item = await db.SaleItems.AsNoTracking().FirstAsync(i => i.SaleId == r.Data.SaleId);
        Assert.Equal(80m, item.UnitPrice);
        Assert.Equal(100m, item.ListUnitPriceSnapshot);
        var sale = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == r.Data.SaleId);
        Assert.Equal(tokenId, sale.ManagerApprovalId);
        var token = await db.ApprovalTokens.IgnoreQueryFilters().AsNoTracking().FirstAsync(t => t.Id == tokenId);
        Assert.NotNull(token.ConsumedAt);
        Assert.True(await db.AuditLogs.IgnoreQueryFilters().AnyAsync(a =>
            a.TenantId == tenant.TenantId && a.Action == AuditAction.SalePriceOverridden && a.EntityId == item.Id));
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Override_TokenApprovedForDifferentPrice_IsRefused()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();
        // Manager approved 90; cashier submits 80 (same acknowledged total trick does not help).
        var tokenId = await SeedToken(db, tenant.TenantId, user.UserId, Hash(variantId, 1m, 90m, 80m));

        var r = await (await Handler(db, tenant, user)).Handle(Cmd(variantId, 80m, 80m, tokenId), CancellationToken.None);

        Assert.False(r.IsSuccess);
        Assert.Equal("manager_approval_payload_mismatch", r.Code);
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Override_TokenApprovedWithoutOverride_CannotAuthoriseOne()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();
        var tokenId = await SeedToken(db, tenant.TenantId, user.UserId, Hash(variantId, 1m, null, 80m));

        var r = await (await Handler(db, tenant, user)).Handle(Cmd(variantId, 80m, 80m, tokenId), CancellationToken.None);

        Assert.False(r.IsSuccess);
        Assert.Equal("manager_approval_payload_mismatch", r.Code);
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Override_GstIsChargedOnTheApprovedPrice()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariant(db, tenant.TenantId, 250m, gstRate: 12m);
        var user = new TestUserContext();
        // 200 exclusive + 12% GST = 224.
        var tokenId = await SeedToken(db, tenant.TenantId, user.UserId, Hash(variantId, 1m, 200m, 224m));

        var r = await (await Handler(db, tenant, user)).Handle(Cmd(variantId, 200m, 224m, tokenId), CancellationToken.None);

        Assert.True(r.IsSuccess, r.Error);
        var item = await db.SaleItems.AsNoTracking().FirstAsync(i => i.SaleId == r.Data!.SaleId);
        Assert.Equal(200m, item.TaxableAmount);
        Assert.Equal(24m, item.GstAmount);
        Assert.Equal(224m, item.LineTotal);
        Assert.Equal(250m, item.ListUnitPriceSnapshot);
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Override_InvalidPrice_IsRefused()
    {
        var (db, tenant) = NewDb();
        await using var _ = db;
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariant(db, tenant.TenantId, 100m);
        var user = new TestUserContext();
        var handler = await Handler(db, tenant, user);

        var zero = await handler.Handle(Cmd(variantId, 0m, 0m, null), CancellationToken.None);
        Assert.False(zero.IsSuccess);
        Assert.Equal("price_override_invalid", zero.Code);

        var threeDp = await handler.Handle(Cmd(variantId, 80.125m, 80.13m, null), CancellationToken.None);
        Assert.False(threeDp.IsSuccess);
        Assert.Equal("price_override_invalid", threeDp.Code);
        await tx.RollbackAsync();
    }

    [Fact]
    public void Hash_WithoutOverride_IsUnchanged_AndOverrideChangesIt()
    {
        var v = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var legacy = ApprovalPayloadHasher.ComputeHash(ApprovalPurpose.SaleDiscount,
            new[] { new ApprovalPayloadHasher.LineInput(v, 1m, DiscountType.Percentage, 11m) }, null, null, 89m);
        var explicitNull = ApprovalPayloadHasher.ComputeHash(ApprovalPurpose.SaleDiscount,
            new[] { new ApprovalPayloadHasher.LineInput(v, 1m, DiscountType.Percentage, 11m, null) }, null, null, 89m);
        var withOverride = ApprovalPayloadHasher.ComputeHash(ApprovalPurpose.SaleDiscount,
            new[] { new ApprovalPayloadHasher.LineInput(v, 1m, DiscountType.Percentage, 11m, 95m) }, null, null, 89m);

        Assert.Equal(legacy, explicitNull);
        Assert.NotEqual(legacy, withOverride);
    }

    [Fact]
    public void Validator_RejectsNonPositiveOrThreeDecimalOverride()
    {
        var validator = new CompleteSale_Validator();
        CompleteSale_Command C(decimal p) => new()
        {
            OperationKey = "op-" + Guid.NewGuid().ToString("N")[..12],
            Items = new() { new() { ProductVariantId = Guid.NewGuid(), Quantity = 1, OverrideUnitPrice = p } },
            Payments = new() { new() { PaymentMode = PaymentMode.Cash, Amount = 1m } },
        };
        Assert.False(validator.Validate(C(0m)).IsValid);
        Assert.False(validator.Validate(C(-5m)).IsValid);
        Assert.False(validator.Validate(C(10.005m)).IsValid);
        Assert.True(validator.Validate(C(10.05m)).IsValid);
    }
}
