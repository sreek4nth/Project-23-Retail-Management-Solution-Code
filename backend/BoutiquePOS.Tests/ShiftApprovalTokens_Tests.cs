using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Approvals.RequestCashVarianceToken;
using BoutiquePOS.Application.Features.Approvals.RequestShiftReopenToken;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class ShiftApprovalTokens_Tests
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
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null) { }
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
        var pinHash = hasher.Hash(pin);
        var manager = new User
        {
            TenantId = tenantId,
            Email = $"mgr-{Guid.NewGuid():N}@example.com",
            PasswordHash = "x",
            PinHash = pinHash,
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

    private static async Task<Shift> SeedOpenShift(BoutiqueDbContext db, Guid tenantId, Guid cashierId)
    {
        var shift = new Shift
        {
            TenantId = tenantId,
            StoreId = Guid.NewGuid(),
            CashierUserId = cashierId,
            OpenedByUserId = cashierId,
            OpenedAt = DateTime.UtcNow,
            BusinessDate = DateOnly.FromDateTime(DateTime.UtcNow),
            OpeningFloat = 500m,
            Status = ShiftStatus.Open,
            CreatedAt = DateTime.UtcNow,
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

        var closeRes = await closeHandler.Handle(new CloseShift_Command
        {
            ShiftId = shift.Id,
            CountedCash = 500m,
        }, CancellationToken.None);

        Assert.True(closeRes.IsSuccess);
        return await db.Shifts.FindAsync(shift.Id);
    }

    [Fact]
    public async Task RequestCashVarianceToken_ValidPin_IssuesTokenWithPayloadHash()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var (mgrId, mgrEmail, pin) = await SeedManager(db, tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var user = new TestUserContext { UserId = cashierId };
        var handler = new RequestCashVarianceToken_Handler(
            db, tenant, user, NewHasher(), new DailyReconciliationService(db, tenant));

        var res = await handler.Handle(new RequestCashVarianceToken_Command
        {
            ShiftId = shift.Id,
            ManagerEmail = mgrEmail,
            Pin = pin,
            CountedCash = 750m,
            VarianceReason = "Surplus cash found in drawer",
        }, CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.NotEqual(Guid.Empty, res.Data.ApprovalTokenId);
        Assert.Equal(500m, res.Data.ExpectedCash);
        Assert.Equal(250m, res.Data.Variance);

        var token = await db.ApprovalTokens.FindAsync(res.Data.ApprovalTokenId);
        Assert.NotNull(token);
        Assert.Equal(ApprovalPurpose.CashVarianceException, token.Purpose);
        Assert.Equal(cashierId, token.CashierUserId);
        Assert.Equal(mgrId, token.ManagerUserId);

        var expectedHash = ApprovalPayloadHasher.ComputeCashVarianceHash(
            shift.Id, 500m, 750m, 250m, "Surplus cash found in drawer");
        Assert.Equal(expectedHash, token.ApprovedPayloadHash);
    }

    [Fact]
    public async Task RequestCashVarianceToken_WrongPin_FailsAndIncrementsCount()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var (mgrId, mgrEmail, _) = await SeedManager(db, tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var handler = new RequestCashVarianceToken_Handler(
            db, tenant, new TestUserContext { UserId = cashierId },
            NewHasher(), new DailyReconciliationService(db, tenant));

        var res = await handler.Handle(new RequestCashVarianceToken_Command
        {
            ShiftId = shift.Id,
            ManagerEmail = mgrEmail,
            Pin = "0000",
            CountedCash = 700m,
            VarianceReason = "Reason",
        }, CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal("Invalid PIN.", res.Error);

        var mgr = await db.Users.FindAsync(mgrId);
        Assert.Equal(1, mgr.FailedLoginCount);
    }

    [Fact]
    public async Task RequestCashVarianceToken_CashierRole_CannotApprove()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId1 = await SeedCashier(db, tenantId);
        var cashierId2 = await SeedCashier(db, tenantId);
        var cashier2 = await db.Users.FindAsync(cashierId2);
        var shift = await SeedOpenShift(db, tenantId, cashierId1);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var handler = new RequestCashVarianceToken_Handler(
            db, tenant, new TestUserContext { UserId = cashierId1 },
            NewHasher(), new DailyReconciliationService(db, tenant));

        var res = await handler.Handle(new RequestCashVarianceToken_Command
        {
            ShiftId = shift.Id,
            ManagerEmail = cashier2.Email,
            Pin = "9999",
            CountedCash = 700m,
            VarianceReason = "Reason",
        }, CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal("This user cannot approve. Only managers and owners can.", res.Error);
    }

    [Fact]
    public async Task RequestShiftReopenToken_ValidPin_IssuesTokenWithPayloadHash()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var (mgrId, mgrEmail, pin) = await SeedManager(db, tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedClosedShift(db, tenantId, cashierId);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var user = new TestUserContext { UserId = cashierId };
        var handler = new RequestShiftReopenToken_Handler(
            db, tenant, user, NewHasher());

        var res = await handler.Handle(new RequestShiftReopenToken_Command
        {
            ShiftId = shift.Id,
            ManagerEmail = mgrEmail,
            Pin = pin,
            Reason = "Forgot to enter final cash drop",
        }, CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.NotEqual(Guid.Empty, res.Data.ApprovalTokenId);

        var token = await db.ApprovalTokens.FindAsync(res.Data.ApprovalTokenId);
        Assert.NotNull(token);
        Assert.Equal(ApprovalPurpose.ShiftReopen, token.Purpose);
        Assert.Equal(cashierId, token.CashierUserId);
        Assert.Equal(mgrId, token.ManagerUserId);

        var expectedHash = ApprovalPayloadHasher.ComputeShiftReopenHash(
            shift.Id, "Forgot to enter final cash drop");
        Assert.Equal(expectedHash, token.ApprovedPayloadHash);
    }

    [Fact]
    public async Task RequestShiftReopenToken_AfterPreviousExpiredUnused_IssuesNew_AndSupersedesOld()
    {
        // C4 NEW-4 regression: an expired, unconsumed token for the same shift used to
        // block re-issue with a unique-index violation (HTTP 500).
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var (_, mgrEmail, pin) = await SeedManager(db, tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedClosedShift(db, tenantId, cashierId);

        var handler = new RequestShiftReopenToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = cashierId }, NewHasher());
        var cmd = new RequestShiftReopenToken_Command
        {
            ShiftId = shift.Id, ManagerEmail = mgrEmail, Pin = pin, Reason = "Recount drawer",
        };

        var first = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        // While the first is still valid, a second request is refused readably (no DB error).
        var whilePending = await handler.Handle(cmd, CancellationToken.None);
        Assert.False(whilePending.IsSuccess);
        Assert.Equal("approval_pending", whilePending.Code);

        // Let the first lapse unused, then request again.
        await db.ApprovalTokens.Where(t => t.Id == first.Data!.ApprovalTokenId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddSeconds(-1)));
        db.ChangeTracker.Clear();

        var second = await handler.Handle(cmd, CancellationToken.None);
        Assert.True(second.IsSuccess, second.Error);
        Assert.NotEqual(first.Data!.ApprovalTokenId, second.Data!.ApprovalTokenId);

        db.ChangeTracker.Clear();
        var old = await db.ApprovalTokens.SingleAsync(t => t.Id == first.Data.ApprovalTokenId);
        Assert.NotNull(old.SupersededAt);
        Assert.Null(old.ConsumedAt);
        var fresh = await db.ApprovalTokens.SingleAsync(t => t.Id == second.Data.ApprovalTokenId);
        Assert.Null(fresh.SupersededAt);
    }

    [Fact]
    public async Task RequestShiftReopenToken_ShiftNotClosed_Fails()
    {
        var tenantId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var (mgrId, mgrEmail, pin) = await SeedManager(db, tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var handler = new RequestShiftReopenToken_Handler(
            db, tenant, new TestUserContext { UserId = cashierId }, NewHasher());

        var res = await handler.Handle(new RequestShiftReopenToken_Command
        {
            ShiftId = shift.Id,
            ManagerEmail = mgrEmail,
            Pin = pin,
            Reason = "Trying to reopen open shift",
        }, CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal("Shift is not closed; a reopen token applies only to a closed shift.", res.Error);
    }
}
