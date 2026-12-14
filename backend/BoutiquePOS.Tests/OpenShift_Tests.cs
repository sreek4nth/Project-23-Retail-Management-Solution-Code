using BoutiquePOS.Application.Features.Shifts.OpenShift;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class OpenShift_Tests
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
        public string Role { get; set; } = "StoreManager";
    }

    private class TestAuditLog : IAuditLogService
    {
        public int LogCount { get; private set; }
        public AuditAction? LastAction { get; private set; }

        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default)
        {
            LogCount++;
            LastAction = action;
            return Task.CompletedTask;
        }

        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null)
        {
            LogCount++;
            LastAction = action;
        }
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<Guid> SeedUser(BoutiqueDbContext db, Guid tenantId, bool isActive = true)
    {
        var user = new User
        {
            TenantId     = tenantId,
            Email        = $"test-{Guid.NewGuid():N}@example.com",
            PasswordHash = "x",
            FullName     = "Test Cashier",
            Role         = UserRole.Cashier,
            IsActive     = isActive,
            CreatedAt    = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static OpenShift_Handler NewHandler(
        BoutiqueDbContext db, Guid tenantId, TestAuditLog audit)
    {
        // Non-inserting tests (guards fire before SaveChanges) can use a
        // non-persisted opener id.
        return NewHandler(db, tenantId, Guid.NewGuid(), audit);
    }

    private static OpenShift_Handler NewHandler(
        BoutiqueDbContext db, Guid tenantId, Guid openerUserId, TestAuditLog audit,
        string role = "StoreManager")
    {
        return new OpenShift_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = openerUserId, Role = role },
            audit);
    }

    [Fact]
    public async Task Open_ValidShift_CreatesAndAudits()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var openerId  = await SeedUser(db, tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var storeId = Guid.NewGuid();
        var audit = new TestAuditLog();
        var handler = NewHandler(db, tenantId, openerId, audit);

        var result = await handler.Handle(new OpenShift_Command
        {
            StoreId       = storeId,
            CashierUserId = cashierId,
            OpeningFloat  = 500.00m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(storeId, result.Data!.StoreId);
        Assert.Equal(cashierId, result.Data.CashierUserId);
        Assert.Equal(500.00m, result.Data.OpeningFloat);
        Assert.Equal(ShiftStatus.Open, result.Data.Status);
        Assert.Equal(1, audit.LogCount);
        Assert.Equal(AuditAction.ShiftOpened, audit.LastAction);

        var persisted = await db.Shifts
            .FirstAsync(s => s.Id == result.Data.ShiftId && s.TenantId == tenantId);
        var expectedDate = BusinessDayResolver.GetBusinessDate(
            persisted.OpenedAt, new ShopConfiguration());
        Assert.Equal(expectedDate, persisted.BusinessDate);
    }

    [Fact]
    public async Task Open_UnknownCashier_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var result = await handler.Handle(new OpenShift_Command
        {
            StoreId       = Guid.NewGuid(),
            CashierUserId = Guid.NewGuid(),
            OpeningFloat  = 100.00m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Cashier not found", result.Error);
    }

    [Fact]
    public async Task Open_InactiveCashier_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var inactiveId = await SeedUser(db, tenantId, isActive: false);
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var result = await handler.Handle(new OpenShift_Command
        {
            StoreId       = Guid.NewGuid(),
            CashierUserId = inactiveId,
            OpeningFloat  = 100.00m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Cashier not found", result.Error);
    }
    [Fact]
    public async Task Open_SecondShiftForSameTuple_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var openerId  = await SeedUser(db, tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var storeId = Guid.NewGuid();
        var handler = NewHandler(db, tenantId, openerId, new TestAuditLog());

        var first = await handler.Handle(new OpenShift_Command
        {
            StoreId       = storeId,
            CashierUserId = cashierId,
            OpeningFloat  = 100.00m,
        }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        var second = await handler.Handle(new OpenShift_Command
        {
            StoreId       = storeId,
            CashierUserId = cashierId,
            OpeningFloat  = 200.00m,
        }, CancellationToken.None);

        Assert.False(second.IsSuccess);
        Assert.Contains("already exists", second.Error);
    }

    // C4 P0-6: one store per shop. An omitted StoreId resolves to the shop's
    // store; the first open pins it; a different StoreId is refused afterwards.
    [Fact]
    public async Task Open_EmptyStore_PinsShopStore_AndLaterShiftsReuseIt()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var openerId = await SeedUser(db, tenantId);
        var cashierA = await SeedUser(db, tenantId);
        var cashierB = await SeedUser(db, tenantId);
        var handler  = NewHandler(db, tenantId, openerId, new TestAuditLog());

        var first = await handler.Handle(new OpenShift_Command
        {
            StoreId = Guid.Empty, CashierUserId = cashierA, OpeningFloat = 100.00m,
        }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);
        Assert.NotEqual(Guid.Empty, first.Data!.StoreId);

        var config = await db.ShopConfigurations.FirstAsync(c => c.TenantId == tenantId);
        Assert.Equal(first.Data.StoreId, config.StoreId);

        var second = await handler.Handle(new OpenShift_Command
        {
            StoreId = Guid.Empty, CashierUserId = cashierB, OpeningFloat = 50.00m,
        }, CancellationToken.None);
        Assert.True(second.IsSuccess, second.Error);
        Assert.Equal(first.Data.StoreId, second.Data!.StoreId);
    }

    [Fact]
    public async Task Open_DifferentStoreAfterPin_Fails_SingleStore()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var openerId = await SeedUser(db, tenantId);
        var cashierA = await SeedUser(db, tenantId);
        var cashierB = await SeedUser(db, tenantId);
        var handler  = NewHandler(db, tenantId, openerId, new TestAuditLog());

        var first = await handler.Handle(new OpenShift_Command
        {
            StoreId = Guid.NewGuid(), CashierUserId = cashierA, OpeningFloat = 100.00m,
        }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        var other = await handler.Handle(new OpenShift_Command
        {
            StoreId = Guid.NewGuid(), CashierUserId = cashierB, OpeningFloat = 100.00m,
        }, CancellationToken.None);
        Assert.False(other.IsSuccess);
        Assert.Equal("single_store", other.Code);
    }

    // C4 P0-6: cashiers open their own shift (cash is refused without one).
    [Fact]
    public async Task Cashier_OpensOwnShift_WithoutNamingCashier()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog(), role: "Cashier");

        var result = await handler.Handle(new OpenShift_Command
        {
            OpeningFloat = 300.00m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(cashierId, result.Data!.CashierUserId);
        var persisted = await db.Shifts.FirstAsync(s => s.Id == result.Data.ShiftId);
        Assert.Equal(cashierId, persisted.OpenedByUserId);
        Assert.Equal(300.00m, persisted.OpeningFloat);
    }

    [Fact]
    public async Task Cashier_CannotOpenShiftForAnotherCashier()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var otherId   = await SeedUser(db, tenantId);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog(), role: "Cashier");

        var result = await handler.Handle(new OpenShift_Command
        {
            CashierUserId = otherId, OpeningFloat = 100.00m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("shift_open_forbidden", result.Code);
        Assert.False(await db.Shifts.AnyAsync(s => s.TenantId == tenantId));
    }

    [Fact]
    public void Open_NegativeFloat_Fails()
    {
        var validator = new OpenShift_Validator();
        var cmd = new OpenShift_Command
        {
            StoreId       = Guid.NewGuid(),
            CashierUserId = Guid.NewGuid(),
            OpeningFloat  = -1.00m,
        };

        var result = validator.Validate(cmd);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(cmd.OpeningFloat));
    }
}