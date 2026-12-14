// C3 DEC-06: CompleteSale_Handler manager-approval enforcement.
// Validates the server-side >10% discount gate and token lifecycle.

using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using BoutiquePOS.Application.Common.Billing;

namespace BoutiquePOS.Tests;

public class CompleteSaleManagerApprovalTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "Cashier";
    }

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
        t.SetTenant(tid, "c3-mgr-approval-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task<Guid> SeedVariantWithStock(
        BoutiqueDbContext db, Guid tid, decimal sellingPrice, decimal stock)
    {
        var cat = new Category { TenantId = tid, Name = "Cat-" + Guid.NewGuid().ToString("N")[..6], IsActive = true };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var prod = new Product
        {
            TenantId = tid,
            Name = "Widget",
            ProductCode = "PC-" + Guid.NewGuid().ToString("N")[..6],
            CategoryId = cat.Id,
            GstRate = 0m,
            IsTaxInclusive = false,
            IsActive = true
        };
        db.Products.Add(prod);
        await db.SaveChangesAsync();

        var variant = new ProductVariant
        {
            TenantId = tid,
            ProductId = prod.Id,
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            CostPrice = sellingPrice / 2,
            SellingPrice = sellingPrice,
            IsActive = true
        };
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();

        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid,
            ProductVariantId = variant.Id,
            QuantityOnHand = stock,
            LastUpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        return variant.Id;
    }

    private static CompleteSale_Command MakeCommand(
        Guid variantId, decimal sellingPrice, decimal lineDiscountPct, Guid? tokenId)
    {
        var cmd = new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput>
            {
                new()
                {
                    ProductVariantId = variantId,
                    Quantity = 1,
                    LineDiscountType = lineDiscountPct > 0 ? DiscountType.Percentage : null,
                    LineDiscountValue = lineDiscountPct > 0 ? lineDiscountPct : null
                }
            },
            Payments = new List<CompleteSalePaymentInput>
            {
                new()
                {
                    PaymentMode = PaymentMode.Cash,
                    Amount = sellingPrice * (1 - lineDiscountPct / 100m),
                    CashReceived = sellingPrice,
                    CashApplied = sellingPrice * (1 - lineDiscountPct / 100m),
                    ChangeGiven = sellingPrice - (sellingPrice * (1 - lineDiscountPct / 100m)),
                }
            },
            ManagerApprovalTokenId = tokenId
        };
        return cmd;
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_NoDiscount_Succeeds_NoToken()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var cashierId = Guid.NewGuid();

        var userContext = new TestUserContext { UserId = cashierId };
        var tenant = NewTenant(tid, suffix);
        var invoiceGen = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
        var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGen, auditLog , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6
        var cmd = MakeCommand(variantId, 100m, 0m, null);

        var result = await handler.Handle(cmd, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_TenPctDiscount_Succeeds_NoToken()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var cashierId = Guid.NewGuid();

        var userContext = new TestUserContext { UserId = cashierId };
        var tenant = NewTenant(tid, suffix);
        var invoiceGen = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
        var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGen, auditLog , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6
        var cmd = MakeCommand(variantId, 100m, 10m, null);

        var result = await handler.Handle(cmd, CancellationToken.None);

        // 10% is exactly at the limit - cashier can apply it without approval
        Assert.True(result.IsSuccess, result.Error);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_ElevenPctDiscount_NoToken_FailsWithApprovalCode()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var cashierId = Guid.NewGuid();

        var userContext = new TestUserContext { UserId = cashierId };
        var tenant = NewTenant(tid, suffix);
        var invoiceGen = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
        var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGen, auditLog , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6
        var cmd = MakeCommand(variantId, 100m, 11m, null);

        var result = await handler.Handle(cmd, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("manager_approval_required", result.Code);
        Assert.Contains("exceeds", result.Error, StringComparison.OrdinalIgnoreCase);

        // No sale posted
        Assert.Equal(0, await db.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == tid));

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_ElevenPctDiscount_ValidToken_Succeeds_TokenConsumed()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var cashierId = Guid.NewGuid();
        var managerId = Guid.NewGuid();

        // Seed the token as if VerifyManagerPin_Handler had issued it.
        // C3 follow-up (reviewer 2026-11-09): the handler now rejects tokens
        // without a payload hash, so the seeded token must carry the same hash
        // the verifier would compute for this exact cart.
        // MakeCommand does not set AcknowledgedGrandTotal, so the handler
        // computes the hash with 0m (see request.AcknowledgedGrandTotal ?? 0m).
        var approvedHash = ApprovalPayloadHasher.ComputeHash(ApprovalPurpose.SaleDiscount, 
            new[]
            {
                new ApprovalPayloadHasher.LineInput(
                    variantId,
                    1m,
                    DiscountType.Percentage,
                    11m)
            },
            invoiceDiscountType: null,
            invoiceDiscountValue: null,
            acknowledgedGrandTotal: 0m);

        var token = new ApprovalToken
        {
            Purpose = ApprovalPurpose.SaleDiscount,
            ReferenceEntityType = "Sale",
            TenantId = tid,
            CashierUserId = cashierId,
            ManagerUserId = managerId,
            IssuedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = approvedHash
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();

        var userContext = new TestUserContext { UserId = cashierId };
        var tenant = NewTenant(tid, suffix);
        var invoiceGen = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
        var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGen, auditLog , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6
        var cmd = MakeCommand(variantId, 100m, 11m, token.Id);

        var result = await handler.Handle(cmd, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);

        // Token was consumed
        var updatedToken = await db.ApprovalTokens.IgnoreQueryFilters()
            .FirstAsync(t => t.Id == token.Id);
        Assert.NotNull(updatedToken.ConsumedAt);
        Assert.NotNull(updatedToken.ReferenceEntityId);
        Assert.Equal(result.Data!.SaleId, updatedToken.ReferenceEntityId);

        // Sale points back to the token
        var sale = await db.Sales.IgnoreQueryFilters()
            .FirstAsync(s => s.Id == result.Data.SaleId);
        Assert.Equal(token.Id, sale.ManagerApprovalId);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_ElevenPctDiscount_ExpiredToken_Fails()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var cashierId = Guid.NewGuid();

        // Expired token
        var token = new ApprovalToken
        {
            Purpose = ApprovalPurpose.SaleDiscount,
            ReferenceEntityType = "Sale",
            TenantId = tid,
            CashierUserId = cashierId,
            ManagerUserId = Guid.NewGuid(),
            IssuedAt = DateTime.UtcNow.AddMinutes(-5),
            ExpiresAt = DateTime.UtcNow.AddSeconds(-1)
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();

        var userContext = new TestUserContext { UserId = cashierId };
        var tenant = NewTenant(tid, suffix);
        var invoiceGen = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
        var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGen, auditLog , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6
        var cmd = MakeCommand(variantId, 100m, 11m, token.Id);

        var result = await handler.Handle(cmd, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("approval_token_expired", result.Code);

        // Token still unconsumed
        var unchangedToken = await db.ApprovalTokens.IgnoreQueryFilters()
            .FirstAsync(t => t.Id == token.Id);
        Assert.Null(unchangedToken.ConsumedAt);

        // No sale posted
        Assert.Equal(0, await db.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == tid));

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_ElevenPctDiscount_TokenWithoutPayloadHash_Fails()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var cashierId = Guid.NewGuid();

        // Legacy token: issued before payload binding existed, so no ApprovedPayloadHash.
        // The handler must reject it rather than fall through to the old "skip verification" path.
        var token = new ApprovalToken
        {
            Purpose = ApprovalPurpose.SaleDiscount,
            ReferenceEntityType = "Sale",
            TenantId = tid,
            CashierUserId = cashierId,
            ManagerUserId = Guid.NewGuid(),
            IssuedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = null
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();

        var userContext = new TestUserContext { UserId = cashierId };
        var tenant = NewTenant(tid, suffix);
        var invoiceGen = new InvoiceNumberGenerator(db, tenant);
        var auditLog = new AuditLogService(db, tenant, userContext, new HttpContextAccessor());
        var handler = new CompleteSale_Handler(db, tenant, userContext, invoiceGen, auditLog , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userContext.UserId); // C4 P0-6
        var cmd = MakeCommand(variantId, 100m, 11m, token.Id);

        var result = await handler.Handle(cmd, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("approval_token_missing_payload_hash", result.Code);

        // Token must NOT be consumed
        var unchangedToken = await db.ApprovalTokens.IgnoreQueryFilters()
            .FirstAsync(t => t.Id == token.Id);
        Assert.Null(unchangedToken.ConsumedAt);

        // No sale posted
        Assert.Equal(0, await db.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == tid));

        await tx.RollbackAsync();
    }
}
