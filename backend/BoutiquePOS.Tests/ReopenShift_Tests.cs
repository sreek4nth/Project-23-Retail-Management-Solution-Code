using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Application.Features.Shifts.Reopen;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class ReopenShift_Tests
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

    private class TestAuditLog : IAuditLogService
    {
        public int LogCount { get; private set; }
        public AuditAction? LastAction { get; private set; }

        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default)
        {
            LogCount++; LastAction = action; return Task.CompletedTask;
        }
        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null)
        {
            LogCount++; LastAction = action;
        }
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<Guid> SeedUser(BoutiqueDbContext db, Guid tenantId)
    {
        var user = new User
        {
            TenantId     = tenantId,
            Email        = $"test-{Guid.NewGuid():N}@example.com",
            PasswordHash = "x",
            FullName     = "Test Cashier",
            Role         = UserRole.Cashier,
            IsActive     = true,
            CreatedAt    = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static async Task<Shift> SeedOpenShift(BoutiqueDbContext db, Guid tenantId, Guid cashierId)
    {
        var shift = new Shift
        {
            TenantId       = tenantId,
            StoreId        = Guid.NewGuid(),
            CashierUserId  = cashierId,
            OpenedByUserId = cashierId,
            OpenedAt       = DateTime.UtcNow,
            BusinessDate   = DateOnly.FromDateTime(DateTime.UtcNow),
            OpeningFloat   = 500m,
            Status         = ShiftStatus.Open,
            CreatedAt      = DateTime.UtcNow,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift;
    }

    private static async Task<Shift> SeedClosedShift(BoutiqueDbContext db, Guid tenantId, Guid cashierId)
    {
        var shift = await SeedOpenShift(db, tenantId, cashierId);
        var tenant = new TestTenantContext { TenantId = tenantId };
        var closeHandler = new CloseShift_Handler(
            db, tenant, new TestUserContext { UserId = cashierId },
            new TestAuditLog(), new DailyReconciliationService(db, tenant));
        var closed = await closeHandler.Handle(new CloseShift_Command
        {
            ShiftId     = shift.Id,
            CountedCash = 500m,
        }, CancellationToken.None);
        if (!closed.IsSuccess) throw new InvalidOperationException("Seed close failed: " + closed.Error);
        return await db.Shifts.FirstAsync(s => s.Id == shift.Id);
    }

    private static ReopenShift_Handler NewHandler(
        BoutiqueDbContext db, Guid tenantId, Guid userId, TestAuditLog audit)
        => new ReopenShift_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = userId },
            audit);

    private static ApprovalToken MakeReopenToken(
        Guid tenantId, Guid cashierId, Guid shiftId, string reason,
        DateTime? expiresAt = null, DateTime? consumedAt = null)
    {
        var hash = ApprovalPayloadHasher.ComputeShiftReopenHash(shiftId, reason);
        return new ApprovalToken
        {
            TenantId            = tenantId,
            CashierUserId       = cashierId,
            ManagerUserId       = Guid.NewGuid(),
            Purpose             = ApprovalPurpose.ShiftReopen,
            IssuedAt            = DateTime.UtcNow,
            ExpiresAt           = expiresAt ?? DateTime.UtcNow.AddSeconds(60),
            ConsumedAt          = consumedAt,
            ApprovedPayloadHash = hash,
            CreatedAt           = DateTime.UtcNow,
        };
    }

    [Fact]
    public async Task Reopen_ClosedShiftWithValidToken_Succeeds()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedClosedShift(db, tenantId, cashierId);
        var closeIdBefore = shift.CurrentCloseId;
        Assert.NotNull(closeIdBefore);

        var reason = "Counted wrong drawer";
        var token = MakeReopenToken(tenantId, cashierId, shift.Id, reason);
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();

        var audit = new TestAuditLog();
        var handler = NewHandler(db, tenantId, cashierId, audit);
        var result = await handler.Handle(new ReopenShift_Command
        {
            ShiftId               = shift.Id,
            Reason                = reason,
            ReopenApprovalTokenId = token.Id,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(ShiftStatus.Open, result.Data!.Status);
        Assert.Equal(1, audit.LogCount);
        Assert.Equal(AuditAction.ShiftReopened, audit.LastAction);

        var persisted = await db.Shifts.FirstAsync(s => s.Id == shift.Id);
        Assert.Equal(ShiftStatus.Open, persisted.Status);
        Assert.NotNull(persisted.ReopenedAt);
        Assert.Equal(closeIdBefore, persisted.CurrentCloseId);
        Assert.Null(persisted.ClosedAt);

        var persistedToken = await db.ApprovalTokens.FirstAsync(t => t.Id == token.Id);
        Assert.NotNull(persistedToken.ConsumedAt);
        Assert.Equal("Shift", persistedToken.ReferenceEntityType);
        Assert.Equal(shift.Id, persistedToken.ReferenceEntityId);
    }

    [Fact]
    public async Task Reopen_OpenShift_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId);

        var token = MakeReopenToken(tenantId, cashierId, shift.Id, "x");
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();

        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());
        var result = await handler.Handle(new ReopenShift_Command
        {
            ShiftId               = shift.Id,
            Reason                = "x",
            ReopenApprovalTokenId = token.Id,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("not closed", result.Error);
    }
    [Fact]
    public async Task Reopen_WithoutToken_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedClosedShift(db, tenantId, cashierId);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var result = await handler.Handle(new ReopenShift_Command
        {
            ShiftId               = shift.Id,
            Reason                = "x",
            ReopenApprovalTokenId = Guid.Empty,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("token is required", result.Error);
    }

    [Fact]
    public async Task Reopen_WrongPayloadToken_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedClosedShift(db, tenantId, cashierId);

        var token = MakeReopenToken(tenantId, cashierId, shift.Id, "different reason");
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();

        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());
        var result = await handler.Handle(new ReopenShift_Command
        {
            ShiftId               = shift.Id,
            Reason                = "the reason we actually submit",
            ReopenApprovalTokenId = token.Id,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("payload does not match", result.Error);

        var persistedToken = await db.ApprovalTokens.FirstAsync(t => t.Id == token.Id);
        Assert.Null(persistedToken.ConsumedAt);

        var persistedShift = await db.Shifts.FirstAsync(s => s.Id == shift.Id);
        Assert.Equal(ShiftStatus.Closed, persistedShift.Status);
    }

    [Fact]
    public async Task Reopen_ConsumedToken_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedClosedShift(db, tenantId, cashierId);

        var token = MakeReopenToken(
            tenantId, cashierId, shift.Id, "x", consumedAt: DateTime.UtcNow.AddSeconds(-5));
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();

        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());
        var result = await handler.Handle(new ReopenShift_Command
        {
            ShiftId               = shift.Id,
            Reason                = "x",
            ReopenApprovalTokenId = token.Id,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("already been consumed", result.Error);
    }
}