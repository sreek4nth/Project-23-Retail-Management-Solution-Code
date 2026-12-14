// C3 DEC-06: SetManagerPin_Handler tests.

using BoutiquePOS.Application.Features.ManagerApproval.SetPin;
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

public class SetManagerPinHandlerTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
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
        t.SetTenant(tid, "c3-pin-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task<User> SeedUser(
        BoutiqueDbContext db, Guid tid, string email, UserRole role, string fullName = "Test User")
    {
        var u = new User
        {
            TenantId = tid,
            Email = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("password"),
            FullName = fullName,
            Role = role,
            IsActive = true
        };
        db.Users.Add(u);
        await db.SaveChangesAsync();
        return u;
    }

    [PostgreSqlC1Fact]
    public async Task Set_ManagerWithValidPin_HashesAndStores()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var manager = await SeedUser(db, tid, "mgr@test.example", UserRole.StoreManager, "Manager One");

        var handler = new SetManagerPin_Handler(
            db,
            new TestUserContext { UserId = manager.Id, Role = "StoreManager" },
            new PasswordHasher());

        var result = await handler.Handle(
            new SetManagerPin_Command { Pin = "1234" },
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(manager.Id, result.Data!.ManagerUserId);

        // Reload from DB to confirm the hash was persisted
        var updated = await db.Users.IgnoreQueryFilters().FirstAsync(u => u.Id == manager.Id);
        Assert.NotNull(updated.PinHash);
        Assert.NotEqual("1234", updated.PinHash);
        Assert.True(BCrypt.Net.BCrypt.Verify("1234", updated.PinHash));
        Assert.NotNull(updated.PinSetAt);
        Assert.True((DateTime.UtcNow - updated.PinSetAt!.Value).TotalSeconds < 5);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Set_CashierRole_ReturnsFailure()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var cashier = await SeedUser(db, tid, "cash@test.example", UserRole.Cashier, "Cashier One");

        var handler = new SetManagerPin_Handler(
            db,
            new TestUserContext { UserId = cashier.Id, Role = "Cashier" },
            new PasswordHasher());

        var result = await handler.Handle(
            new SetManagerPin_Command { Pin = "1234" },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("managers and owners", result.Error, StringComparison.OrdinalIgnoreCase);

        var updated = await db.Users.IgnoreQueryFilters().FirstAsync(u => u.Id == cashier.Id);
        Assert.Null(updated.PinHash);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Set_RotateExistingPin_OverwritesPrevious()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        var manager = await SeedUser(db, tid, "mgr@test.example", UserRole.BoutiqueOwner, "Manager Two");

        var handler = new SetManagerPin_Handler(
            db,
            new TestUserContext { UserId = manager.Id, Role = "BoutiqueOwner" },
            new PasswordHasher());

        var first = await handler.Handle(new SetManagerPin_Command { Pin = "1234" }, CancellationToken.None);
        Assert.True(first.IsSuccess);

        // Small delay so PinSetAt definitely advances
        await Task.Delay(20);

        var second = await handler.Handle(new SetManagerPin_Command { Pin = "9999" }, CancellationToken.None);
        Assert.True(second.IsSuccess);

        var updated = await db.Users.IgnoreQueryFilters().FirstAsync(u => u.Id == manager.Id);
        Assert.False(BCrypt.Net.BCrypt.Verify("1234", updated.PinHash));
        Assert.True(BCrypt.Net.BCrypt.Verify("9999", updated.PinHash));

        await tx.RollbackAsync();
    }
}