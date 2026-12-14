// C3 Item 2b: manager approval token bound to the exact financial payload.
// Verifies that changing items, quantities, or totals after approval rejects
// the sale with manager_approval_payload_mismatch.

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
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class CompleteSalePayloadBindingTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "Cashier";
    }

    private sealed class TestInvoiceGen : IInvoiceNumberGenerator
    {
        private int _n;
        public Task<string> GenerateNextInvoiceNumberAsync(CancellationToken ct = default)
            => Task.FromResult("INV-" + (++_n).ToString("D6"));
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
        t.SetTenant(tid, "c3-payload-bind-" + suffix);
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

    private static CompleteSale_Handler MakeHandler(BoutiqueDbContext db, Guid tid)
    {
        var tenant = (ITenantContext)NewTenant(tid, "x");
        var user = new TestUserContext();
        TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId).GetAwaiter().GetResult(); // C4 P0-6
        return new CompleteSale_Handler(
            db,
            tenant,
            user,
            new TestInvoiceGen(),
            new AuditLogService(db, tenant, user, new Microsoft.AspNetCore.Http.HttpContextAccessor()) , new StoreCreditService(db));
    }

    private static string ComputeHash(Guid variantId, decimal quantity, decimal lineDiscountPct, decimal acknowledgedGrandTotal)
    {
        return ApprovalPayloadHasher.ComputeHash(ApprovalPurpose.SaleDiscount, 
            new[] { new ApprovalPayloadHasher.LineInput(variantId, quantity, DiscountType.Percentage, lineDiscountPct) },
            invoiceDiscountType: null,
            invoiceDiscountValue: null,
            acknowledgedGrandTotal: acknowledgedGrandTotal);
    }

    private static async Task<ApprovalToken> SeedToken(
        BoutiqueDbContext db, Guid tid, Guid cashierId, string payloadHash)
    {
        var token = new ApprovalToken
        {
            TenantId = tid,
            CashierUserId = cashierId,
            ManagerUserId = Guid.NewGuid(),
            Purpose = ApprovalPurpose.SaleDiscount,
            ReferenceEntityType = "Sale",
            IssuedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = payloadHash,
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();
        return token;
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_TokenWithMatchingPayload_Succeeds()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariantWithStock(db, tid, 100m, 5m);
        var cashierId = Guid.NewGuid();
        var hash = ComputeHash(variantId, 1m, 11m, 89m);
        var token = await SeedToken(db, tid, cashierId, hash);

        var userCtx = new TestUserContext { UserId = cashierId };
        var tenant = (ITenantContext)NewTenant(tid, "x");
        var handler = new CompleteSale_Handler(db, tenant, userCtx, new TestInvoiceGen(),
            new AuditLogService(db, tenant, userCtx, new Microsoft.AspNetCore.Http.HttpContextAccessor()) , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userCtx.UserId); // C4 P0-6

        var cmd = new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = variantId, Quantity = 1, LineDiscountType = DiscountType.Percentage, LineDiscountValue = 11m }
            },
            Payments = new List<CompleteSalePaymentInput> { new() { PaymentMode = PaymentMode.Cash, Amount = 89m, CashReceived = 89m, CashApplied = 89m, ChangeGiven = 0m } },
            AcknowledgedGrandTotal = 89m,
            ManagerApprovalTokenId = token.Id,
        };
        var r = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(r.IsSuccess, r.Error);
        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task CompleteSale_TokenPayloadMismatch_RejectsWithCode()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();
        var variantId = await SeedVariantWithStock(db, tid, 100m, 10m);
        var cashierId = Guid.NewGuid();
        // Token was issued for quantity=1, but cashier swaps to quantity=2 after approval.
        var hashForQty1 = ComputeHash(variantId, 1m, 11m, 89m);
        var token = await SeedToken(db, tid, cashierId, hashForQty1);

        var userCtx = new TestUserContext { UserId = cashierId };
        var tenant = (ITenantContext)NewTenant(tid, "x");
        var handler = new CompleteSale_Handler(db, tenant, userCtx, new TestInvoiceGen(),
            new AuditLogService(db, tenant, userCtx, new Microsoft.AspNetCore.Http.HttpContextAccessor()) , new StoreCreditService(db));
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, userCtx.UserId); // C4 P0-6

        var cmd = new CompleteSale_Command
        {
            Items = new List<CompleteSaleLineInput>
            {
                new() { ProductVariantId = variantId, Quantity = 2, LineDiscountType = DiscountType.Percentage, LineDiscountValue = 11m }
            },
            Payments = new List<CompleteSalePaymentInput> { new() { PaymentMode = PaymentMode.Cash, Amount = 178m, CashReceived = 178m, CashApplied = 178m, ChangeGiven = 0m } },
            AcknowledgedGrandTotal = 178m,
            ManagerApprovalTokenId = token.Id,
        };
        var r = await handler.Handle(cmd, CancellationToken.None);
        Assert.False(r.IsSuccess);
        Assert.Equal("manager_approval_payload_mismatch", r.Code);
        await tx.RollbackAsync();
    }
}
