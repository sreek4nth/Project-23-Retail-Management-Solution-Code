using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.DamagedStock;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

// C4 follow-up: DisposeStock_Handler required a DamagedStockWriteOff/
// DamagedStockReinstatement approval token, but nothing in the API issued one.
// These tests cover the new issuer (RequestDamagedStockToken_Command) and its
// hash binding - the same payload hash DisposeStock_Handler recomputes and
// checks on consumption (see DisposeStock_Tests, which seeds via this same
// hash function to stay consistent with the real issuance path).
public class RequestDamagedStockToken_Tests
{
    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
        ?? throw new InvalidOperationException("Set ConnectionStrings__DefaultConnection to the boutiquepos_c1 test database.");

    private class TestTenantContext : ITenantContext
    {
        public Guid TenantId { get; set; }
        public string TenantSlug => "test";
        public bool IsResolved => true;
    }

    private class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; set; }
        public string Role { get; set; } = "Cashier";
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static IPasswordHasher NewHasher() => new PasswordHasher();

    private static async Task<(Guid managerId, string managerEmail, string pin)> SeedManager(
        BoutiqueDbContext db, Guid tenantId, UserRole role = UserRole.StoreManager)
    {
        var hasher = NewHasher();
        var pin = "1234";
        var manager = new User
        {
            TenantId = tenantId,
            Email = $"mgr-{Guid.NewGuid():N}@example.com",
            PasswordHash = "x",
            PinHash = hasher.Hash(pin),
            FullName = "Test Manager",
            Role = role,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(manager);
        await db.SaveChangesAsync();
        return (manager.Id, manager.Email, pin);
    }

    private static async Task<Guid> SeedCashier(BoutiqueDbContext db, Guid tenantId)
    {
        var user = new User
        {
            TenantId = tenantId,
            Email = $"cashier-{Guid.NewGuid():N}@example.com",
            PasswordHash = "x",
            PinHash = NewHasher().Hash("9999"),
            FullName = "Test Cashier",
            Role = UserRole.Cashier,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static async Task<Guid> SeedVariant(BoutiqueDbContext db, Guid tenantId)
    {
        var category = new Category
        {
            TenantId = tenantId, Name = "Cat", IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Categories.Add(category);
        var product = new Product
        {
            TenantId = tenantId, Name = "Prod",
            ProductCode = "P-" + Guid.NewGuid().ToString("N").Substring(0, 6),
            CategoryId = category.Id, IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Products.Add(product);
        var variant = new ProductVariant
        {
            TenantId = tenantId, ProductId = product.Id,
            Sku = "SKU-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            SellingPrice = 100m, CostPrice = 60m, CreatedAt = DateTime.UtcNow,
        };
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();
        return variant.Id;
    }

    [Fact]
    public async Task ValidPin_WriteOff_IssuesTokenWithHashDisposeStockHandlerAccepts()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var (mgrId, mgrEmail, pin) = await SeedManager(db, tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var variantId = await SeedVariant(db, tenantId);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var handler = new RequestDamagedStockToken_Handler(
            db, tenant, new TestUserContext { UserId = cashierId }, NewHasher());

        var res = await handler.Handle(new RequestDamagedStockToken_Command
        {
            ProductVariantId = variantId,
            Quantity = 2m,
            From = "Damaged",
            To = "WrittenOff",
            Reason = "Beyond repair",
            ManagerEmail = mgrEmail,
            Pin = pin,
        }, CancellationToken.None);

        Assert.True(res.IsSuccess, res.Error);
        var token = await db.ApprovalTokens.FindAsync(res.Data!.ApprovalTokenId);
        Assert.NotNull(token);
        Assert.Equal(ApprovalPurpose.DamagedStockWriteOff, token.Purpose);
        Assert.Equal(cashierId, token.CashierUserId);
        Assert.Equal(mgrId, token.ManagerUserId);

        var expectedHash = ApprovalPayloadHasher.ComputeDamagedStockHash(
            variantId, 2m, "Damaged", "WrittenOff", "Beyond repair");
        Assert.Equal(expectedHash, token.ApprovedPayloadHash);
    }

    [Fact]
    public async Task Reinstatement_UsesReinstatementPurpose()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var (_, mgrEmail, pin) = await SeedManager(db, tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var variantId = await SeedVariant(db, tenantId);

        var handler = new RequestDamagedStockToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = cashierId }, NewHasher());

        var res = await handler.Handle(new RequestDamagedStockToken_Command
        {
            ProductVariantId = variantId,
            Quantity = 1m,
            From = "Damaged",
            To = "Sellable",
            Reason = "repaired",
            ManagerEmail = mgrEmail,
            Pin = pin,
        }, CancellationToken.None);

        Assert.True(res.IsSuccess, res.Error);
        var token = await db.ApprovalTokens.FindAsync(res.Data!.ApprovalTokenId);
        Assert.Equal(ApprovalPurpose.DamagedStockReinstatement, token!.Purpose);
    }

    [Fact]
    public async Task TransitionNotRequiringApproval_IsRejected()
    {
        // Sellable -> Damaged never needs a manager; the issuer must not hand out
        // a token for it (DisposeStock_Handler would never ask for one either).
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var (_, mgrEmail, pin) = await SeedManager(db, tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var variantId = await SeedVariant(db, tenantId);

        var handler = new RequestDamagedStockToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = cashierId }, NewHasher());

        var res = await handler.Handle(new RequestDamagedStockToken_Command
        {
            ProductVariantId = variantId,
            Quantity = 1m,
            From = "Sellable",
            To = "Damaged",
            Reason = "defect",
            ManagerEmail = mgrEmail,
            Pin = pin,
        }, CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Contains("does not require manager approval", res.Error);
    }

    [Fact]
    public async Task ManagerFromAnotherTenant_CannotApprove()
    {
        // NEW-5-style: a manager who is genuinely valid in a DIFFERENT tenant,
        // even with their own correct PIN, must never approve across tenants.
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        using var dbA = NewDb(tenantA);
        using var dbB = NewDb(tenantB);
        var (_, mgrEmailB, pinB) = await SeedManager(dbB, tenantB);
        var cashierIdA = await SeedCashier(dbA, tenantA);
        var variantIdA = await SeedVariant(dbA, tenantA);

        var handler = new RequestDamagedStockToken_Handler(
            dbA, new TestTenantContext { TenantId = tenantA },
            new TestUserContext { UserId = cashierIdA }, NewHasher());

        var res = await handler.Handle(new RequestDamagedStockToken_Command
        {
            ProductVariantId = variantIdA,
            Quantity = 1m,
            From = "Damaged",
            To = "WrittenOff",
            Reason = "test",
            ManagerEmail = mgrEmailB,
            Pin = pinB,
        }, CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal("Manager not found.", res.Error);
    }

    [Fact]
    public async Task WrongPin_FailsAndIncrementsCount()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var (mgrId, mgrEmail, _) = await SeedManager(db, tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var variantId = await SeedVariant(db, tenantId);

        var handler = new RequestDamagedStockToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = cashierId }, NewHasher());

        var res = await handler.Handle(new RequestDamagedStockToken_Command
        {
            ProductVariantId = variantId,
            Quantity = 1m,
            From = "Damaged",
            To = "WrittenOff",
            Reason = "test",
            ManagerEmail = mgrEmail,
            Pin = "0000",
        }, CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal("Invalid PIN.", res.Error);

        var mgr = await db.Users.FindAsync(mgrId);
        Assert.Equal(1, mgr!.FailedLoginCount);
    }
}
