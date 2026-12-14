// C3 DEC-06: VerifyManagerPin_Handler tests.

using BoutiquePOS.Application.Features.ManagerApproval.VerifyPin;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class VerifyManagerPinHandlerTests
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
        t.SetTenant(tid, "c3-verify-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task<User> SeedUser(
        BoutiqueDbContext db, Guid tid, string email, UserRole role,
        string fullName = "User", string? plainPin = null)
    {
        var u = new User
        {
            TenantId = tid,
            Email = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("password"),
            FullName = fullName,
            Role = role,
            IsActive = true,
            PinHash = plainPin is not null ? BCrypt.Net.BCrypt.HashPassword(plainPin) : null,
            PinSetAt = plainPin is not null ? DateTime.UtcNow : null
        };
        db.Users.Add(u);
        await db.SaveChangesAsync();
        return u;
    }

    [PostgreSqlC1Fact]
    public async Task Verify_ValidPin_IssuesToken()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var manager = await SeedUser(db, tid, "mgr@test.example", UserRole.StoreManager, "Mgr One", "1234");
        var cashier = await SeedUser(db, tid, "cash@test.example", UserRole.Cashier, "Cashier One");

        var handler = new VerifyManagerPin_Handler(
            db,
            NewTenant(tid, suffix),
            new TestUserContext { UserId = cashier.Id, Role = "Cashier" },
            new PasswordHasher());

        var result = await handler.Handle(
            new VerifyManagerPin_Command { ManagerEmail = "mgr@test.example", Pin = "1234" },
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotEqual(Guid.Empty, result.Data!.ApprovalTokenId);
        Assert.Equal("Mgr One", result.Data.ManagerName);
        Assert.True(result.Data.ExpiresAt > DateTime.UtcNow);

        var token = await db.ApprovalTokens.IgnoreQueryFilters()
            .FirstAsync(t => t.Id == result.Data.ApprovalTokenId);
        Assert.Equal(cashier.Id, token.CashierUserId);
        Assert.Equal(manager.Id, token.ManagerUserId);
        Assert.Null(token.ConsumedAt);
        Assert.Null(token.ReferenceEntityId);
        Assert.Equal(tid, token.TenantId);

        // Manager failed-login counter should be reset on success
        var mgrAfter = await db.Users.IgnoreQueryFilters().FirstAsync(u => u.Id == manager.Id);
        Assert.Equal(0, mgrAfter.FailedLoginCount);
        Assert.Null(mgrAfter.LockedUntil);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Verify_WrongPin_IncrementsFailedCount()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var manager = await SeedUser(db, tid, "mgr@test.example", UserRole.StoreManager, "Mgr", "1234");
        var cashier = await SeedUser(db, tid, "cash@test.example", UserRole.Cashier, "Cashier");

        var handler = new VerifyManagerPin_Handler(
            db,
            NewTenant(tid, suffix),
            new TestUserContext { UserId = cashier.Id, Role = "Cashier" },
            new PasswordHasher());

        var result = await handler.Handle(
            new VerifyManagerPin_Command { ManagerEmail = "mgr@test.example", Pin = "0000" },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("invalid pin", result.Error, StringComparison.OrdinalIgnoreCase);

        var mgrAfter = await db.Users.IgnoreQueryFilters().FirstAsync(u => u.Id == manager.Id);
        Assert.Equal(1, mgrAfter.FailedLoginCount);

        // No token issued
        var tokenCount = await db.ApprovalTokens.IgnoreQueryFilters()
            .CountAsync(t => t.TenantId == tid);
        Assert.Equal(0, tokenCount);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Verify_LockedManager_ReturnsFailure()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var manager = await SeedUser(db, tid, "mgr@test.example", UserRole.StoreManager, "Mgr", "1234");
        // Set lockout
        manager.LockedUntil = DateTime.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync();

        var cashier = await SeedUser(db, tid, "cash@test.example", UserRole.Cashier, "Cashier");

        var handler = new VerifyManagerPin_Handler(
            db,
            NewTenant(tid, suffix),
            new TestUserContext { UserId = cashier.Id, Role = "Cashier" },
            new PasswordHasher());

        var result = await handler.Handle(
            new VerifyManagerPin_Command { ManagerEmail = "mgr@test.example", Pin = "1234" },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("locked", result.Error, StringComparison.OrdinalIgnoreCase);

        // No token issued
        var tokenCount = await db.ApprovalTokens.IgnoreQueryFilters()
            .CountAsync(t => t.TenantId == tid);
        Assert.Equal(0, tokenCount);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Verify_NoPinSet_ReturnsFailure()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedUser(db, tid, "mgr@test.example", UserRole.StoreManager, "Mgr", plainPin: null);
        var cashier = await SeedUser(db, tid, "cash@test.example", UserRole.Cashier, "Cashier");

        var handler = new VerifyManagerPin_Handler(
            db,
            NewTenant(tid, suffix),
            new TestUserContext { UserId = cashier.Id, Role = "Cashier" },
            new PasswordHasher());

        var result = await handler.Handle(
            new VerifyManagerPin_Command { ManagerEmail = "mgr@test.example", Pin = "1234" },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("has not set a pin", result.Error, StringComparison.OrdinalIgnoreCase);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Verify_CashierTarget_ReturnsFailure()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedUser(db, tid, "othercash@test.example", UserRole.Cashier, "Other Cashier", "1234");
        var cashier = await SeedUser(db, tid, "cash@test.example", UserRole.Cashier, "Cashier");

        var handler = new VerifyManagerPin_Handler(
            db,
            NewTenant(tid, suffix),
            new TestUserContext { UserId = cashier.Id, Role = "Cashier" },
            new PasswordHasher());

        var result = await handler.Handle(
            new VerifyManagerPin_Command { ManagerEmail = "othercash@test.example", Pin = "1234" },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("cannot approve", result.Error, StringComparison.OrdinalIgnoreCase);

        await tx.RollbackAsync();
    }

    // C4 NEW-5: emails are unique per tenant only. A manager account in another
    // shop (same email, valid PIN there) must not be able to approve in this shop.
    [PostgreSqlC1Fact]
    public async Task Verify_ManagerFromAnotherShop_IsNotFound_NoTokenIssued()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        var otherTid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var email = $"mgr-{suffix}@other-shop.example";
        await SeedUser(db, otherTid, email, UserRole.StoreManager, "Other Shop Mgr", "4321");
        var cashier = await SeedUser(db, tid, $"cash-{suffix}@test.example", UserRole.Cashier, "Cashier One");

        var handler = new VerifyManagerPin_Handler(
            db,
            NewTenant(tid, suffix),
            new TestUserContext { UserId = cashier.Id, Role = "Cashier" },
            new PasswordHasher());

        var result = await handler.Handle(
            new VerifyManagerPin_Command { ManagerEmail = email, Pin = "4321" },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("Manager not found.", result.Error);
        Assert.False(await db.ApprovalTokens.IgnoreQueryFilters().AnyAsync(t => t.CashierUserId == cashier.Id));
        await tx.RollbackAsync();
    }
}
