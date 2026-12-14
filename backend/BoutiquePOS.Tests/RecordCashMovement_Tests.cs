using BoutiquePOS.Application.Features.Shifts.RecordCashMovement;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Audit;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class RecordCashMovement_Tests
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

    private static async Task<Guid> SeedUser(BoutiqueDbContext db, Guid tenantId)
    {
        var user = new User
        {
            TenantId     = tenantId,
            Email        = $"test-{Guid.NewGuid():N}@example.com",
            PasswordHash = "x",
            FullName     = "Test User",
            Role         = UserRole.Cashier,
            IsActive     = true,
            CreatedAt    = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static async Task<Shift> SeedOpenShift(
        BoutiqueDbContext db, Guid tenantId, Guid cashierId, Guid openedByUserId)
    {
        var shift = new Shift
        {
            TenantId       = tenantId,
            StoreId        = Guid.NewGuid(),
            CashierUserId  = cashierId,
            OpenedByUserId = openedByUserId,
            OpenedAt       = DateTime.UtcNow,
            BusinessDate   = DateOnly.FromDateTime(DateTime.UtcNow),
            OpeningFloat   = 100.00m,
            Status         = ShiftStatus.Open,
            CreatedAt      = DateTime.UtcNow,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift;
    }

    private static RecordCashMovement_Handler NewHandler(
        BoutiqueDbContext db, Guid tenantId, Guid recorderId, TestAuditLog audit, string role = "Cashier")
    {
        return new RecordCashMovement_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = recorderId, Role = role },
            audit);
    }

    [Fact]
    public async Task Record_ValidPaidIn_CreatesAndAudits()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId  = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, cashierId);
        var audit = new TestAuditLog();
        var handler = NewHandler(db, tenantId, cashierId, audit);

        var result = await handler.Handle(new RecordCashMovement_Command
        {
            ShiftId  = shift.Id,
            Type     = CashMovementType.PaidIn,
            Reason   = CashMovementReason.MiscDeposit,
            Amount   = 50.00m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(shift.Id, result.Data!.ShiftId);
        Assert.Equal(CashMovementType.PaidIn, result.Data.Type);
        Assert.Equal(50.00m, result.Data.Amount);
        Assert.Equal(cashierId, result.Data.RecordedByUserId);
        Assert.Equal(1, audit.LogCount);
        Assert.Equal(AuditAction.CashMovementRecorded, audit.LastAction);

        var persisted = await db.CashMovements
            .FirstAsync(m => m.Id == result.Data.CashMovementId && m.TenantId == tenantId);
        var expectedDate = BusinessDayResolver.GetBusinessDate(
            persisted.OccurredAt, new ShopConfiguration());
        Assert.Equal(expectedDate, persisted.BusinessDate);
    }

    [Fact]
    public async Task Record_UnknownShift_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var result = await handler.Handle(new RecordCashMovement_Command
        {
            ShiftId = Guid.NewGuid(),
            Type    = CashMovementType.PaidIn,
            Reason  = CashMovementReason.MiscDeposit,
            Amount  = 10.00m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Shift not found", result.Error);
    }

    [Fact]
    public async Task Record_ClosedShift_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, cashierId);
        shift.Status = ShiftStatus.Closed;
        await db.SaveChangesAsync();
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var result = await handler.Handle(new RecordCashMovement_Command
        {
            ShiftId = shift.Id,
            Type    = CashMovementType.PaidIn,
            Reason  = CashMovementReason.MiscDeposit,
            Amount  = 10.00m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Shift is closed", result.Error);
    }
    [Fact]
    public async Task Record_OtherReasonWithoutDetail_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, cashierId);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var result = await handler.Handle(new RecordCashMovement_Command
        {
            ShiftId      = shift.Id,
            Type         = CashMovementType.PaidIn,
            Reason       = CashMovementReason.Other,
            Amount       = 10.00m,
            ReasonDetail = null,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Reason detail is required", result.Error);
    }

    [Fact]
    public async Task Record_OtherReasonWithDetail_Succeeds()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, cashierId);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var result = await handler.Handle(new RecordCashMovement_Command
        {
            ShiftId      = shift.Id,
            Type         = CashMovementType.PaidOut,
            Reason       = CashMovementReason.Other,
            Amount       = 25.00m,
            ReasonDetail = "Bought cleaning supplies",
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("Bought cleaning supplies", result.Data!.ReasonDetail);
    }

    [Fact]
    public void Record_ZeroAmount_Fails()
    {
        var validator = new RecordCashMovement_Validator();
        var cmd = new RecordCashMovement_Command
        {
            ShiftId = Guid.NewGuid(),
            Type    = CashMovementType.PaidIn,
            Reason  = CashMovementReason.MiscDeposit,
            Amount  = 0m,
        };

        var result = validator.Validate(cmd);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(cmd.Amount));
    }

    [Fact]
    public async Task Record_DbCheckConstraint_RejectsOtherWithoutDetail()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, cashierId);

        var bad = new CashMovement
        {
            TenantId         = tenantId,
            ShiftId          = shift.Id,
            Type             = CashMovementType.PaidIn,
            Reason           = CashMovementReason.Other,
            Amount           = 5.00m,
            ReasonDetail     = null,
            BusinessDate     = DateOnly.FromDateTime(DateTime.UtcNow),
            OccurredAt       = DateTime.UtcNow,
            RecordedByUserId = cashierId,
            CreatedAt        = DateTime.UtcNow,
        };
        db.CashMovements.Add(bad);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Record_ByDifferentCashier_IsForbiddenAndCreatesNoMovement()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var ownerCashierId = await SeedUser(db, tenantId);
        var otherCashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, ownerCashierId, ownerCashierId);
        var audit = new TestAuditLog();
        var handler = NewHandler(db, tenantId, otherCashierId, audit);

        var result = await handler.Handle(new RecordCashMovement_Command
        {
            ShiftId = shift.Id,
            Type    = CashMovementType.PaidIn,
            Reason  = CashMovementReason.MiscDeposit,
            Amount  = 50.00m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("cash_movement_forbidden", result.Code);
        Assert.Equal(0, audit.LogCount);
        Assert.Equal(0, await db.CashMovements.CountAsync(m => m.ShiftId == shift.Id));
    }

    [Fact]
    public async Task Record_ByManager_ForAnotherCashiersShift_Succeeds()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var managerId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, cashierId);
        var handler = NewHandler(db, tenantId, managerId, new TestAuditLog(), role: "StoreManager");

        var result = await handler.Handle(new RecordCashMovement_Command
        {
            ShiftId = shift.Id,
            Type    = CashMovementType.PaidIn,
            Reason  = CashMovementReason.MiscDeposit,
            Amount  = 50.00m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(managerId, result.Data!.RecordedByUserId);
        Assert.Equal(1, await db.CashMovements.CountAsync(m => m.ShiftId == shift.Id));
    }

    private static async Task<int> GetBackendPidAsync(BoutiqueDbContext db)
    {
        await db.Database.OpenConnectionAsync();
        return await db.Database.SqlQueryRaw<int>("SELECT pg_backend_pid() AS \"Value\"").SingleAsync();
    }

    private static async Task WaitUntilBlockedByAsync(int waiterPid, int blockerPid, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        await using var admin = new NpgsqlConnection(ConnectionString);
        await admin.OpenAsync();
        while (DateTime.UtcNow < deadline)
        {
            await using var cmd = admin.CreateCommand();
            cmd.CommandText =
                "SELECT wait_event_type, pg_blocking_pids(pid) FROM pg_stat_activity WHERE pid = @pid";
            cmd.Parameters.AddWithValue("pid", waiterPid);
            await using (var reader = await cmd.ExecuteReaderAsync())
            {
                if (await reader.ReadAsync())
                {
                    var waitEventType = reader.IsDBNull(0) ? null : reader.GetString(0);
                    var blockers = reader.GetFieldValue<int[]>(1);
                    if (waitEventType == "Lock" && Array.IndexOf(blockers, blockerPid) >= 0)
                        return;
                }
            }
            await Task.Delay(50);
        }
        throw new TimeoutException(
            $"Backend {waiterPid} was never confirmed blocked specifically by backend {blockerPid} " +
            $"within {timeout} - wait_event_type='Lock' alone isn't proof; pg_blocking_pids must " +
            "name the expected blocker.");
    }

    // Proves the lock handshake and the post-close rejection specifically -
    // NOT the full CloseShift workflow (ExpectedCash computation, variance
    // handling, audit, etc.), which CloseShift_Tests.cs exercises in its own
    // right. Here the "close" is a minimal simulation (hold the lock, flip
    // Status, commit) so the timing is fully ours to control.
    [Fact]
    public async Task Record_WhileCloseHoldsRowLock_FailsOnceShiftIsClosed()
    {
        var tenantId = Guid.NewGuid();
        await using var seedDb = NewDb(tenantId);
        var cashierId = await SeedUser(seedDb, tenantId);
        var shift = await SeedOpenShift(seedDb, tenantId, cashierId, cashierId);

        await using var dbA = NewDb(tenantId);
        await using var txA = await dbA.Database.BeginTransactionAsync();
        var pidA = await GetBackendPidAsync(dbA);
        await dbA.Shifts
            .FromSqlRaw("SELECT * FROM shifts WHERE \"Id\" = {0} AND \"TenantId\" = {1} FOR UPDATE",
                shift.Id, tenantId)
            .IgnoreQueryFilters()
            .FirstAsync();

        await using var dbB = NewDb(tenantId);
        var pidB = await GetBackendPidAsync(dbB);
        var movementTask = Task.Run(() =>
        {
            var handler = NewHandler(dbB, tenantId, cashierId, new TestAuditLog());
            return handler.Handle(new RecordCashMovement_Command
            {
                ShiftId = shift.Id,
                Type    = CashMovementType.PaidIn,
                Reason  = CashMovementReason.MiscDeposit,
                Amount  = 25.00m,
            }, CancellationToken.None);
        });

        await WaitUntilBlockedByAsync(waiterPid: pidB, blockerPid: pidA, TimeSpan.FromSeconds(5));

        await dbA.Database.ExecuteSqlRawAsync(
            "UPDATE shifts SET \"Status\" = {0} WHERE \"Id\" = {1}",
            (int)ShiftStatus.Closed, shift.Id);
        await txA.CommitAsync();

        var result = await movementTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(result.IsSuccess);
        Assert.Contains("Shift is closed", result.Error);
        Assert.Equal(0, await seedDb.CashMovements.CountAsync(m => m.ShiftId == shift.Id));
    }

    // ------------------------------------------------------------------
    // A02-F02: the audit record must commit atomically with the cash
    // movement. Mirrors Close_AuditInsertFails_RollsBackTheWholeCloseAtomically
    // in CloseShift_Tests.cs - same interceptor shape, same rationale.
    // ------------------------------------------------------------------
    private sealed class ThrowOnAuditInsertInterceptor : SaveChangesInterceptor
    {
        private int _triggerCount;
        public int TriggerCount => Volatile.Read(ref _triggerCount);

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var hasNewAuditLog = eventData.Context!.ChangeTracker.Entries<AuditLog>()
                .Any(e => e.State == EntityState.Added);
            if (hasNewAuditLog)
            {
                Interlocked.Increment(ref _triggerCount);
                throw new InvalidOperationException(
                    "Synthetic audit-insert failure (A02-F02 regression test).");
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task Record_AuditInsertFails_RollsBackTheWholeMovementAtomically()
    {
        var tenantId = Guid.NewGuid();
        await using var seedDb = NewDb(tenantId);
        var cashierId = await SeedUser(seedDb, tenantId);
        var shift = await SeedOpenShift(seedDb, tenantId, cashierId, cashierId);

        // A separate DbContext, with the real AuditLogService (not TestAuditLog,
        // which never touches db.AuditLogs and so would never trip this
        // interceptor) and the failure interceptor attached.
        var interceptor = new ThrowOnAuditInsertInterceptor();
        var tenant = new TestTenantContext { TenantId = tenantId };
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .AddInterceptors(interceptor)
            .Options;
        await using var db = new BoutiqueDbContext(options, tenant);
        var user = new TestUserContext { UserId = cashierId, Role = "Cashier" };
        var realAudit = new AuditLogService(db, tenant, user, new HttpContextAccessor());
        var handler = new RecordCashMovement_Handler(db, tenant, user, realAudit);

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(
            new RecordCashMovement_Command
            {
                ShiftId = shift.Id,
                Type    = CashMovementType.PaidIn,
                Reason  = CashMovementReason.MiscDeposit,
                Amount  = 25.00m,
            },
            CancellationToken.None));

        // The test is only meaningful if the interceptor actually fired. If this
        // is ever 0, the test above would be passing for the wrong reason (e.g.
        // some unrelated exception), so fail loudly rather than silently pass.
        Assert.Equal(1, interceptor.TriggerCount);

        // Verify persisted state with a fresh, uninstrumented DbContext.
        await using var verifyDb = NewDb(tenantId);
        var movementCount = await verifyDb.CashMovements.CountAsync(m => m.ShiftId == shift.Id);
        Assert.Equal(0, movementCount);

        var auditCount = await verifyDb.AuditLogs
            .CountAsync(a => a.TenantId == tenantId && a.Action == AuditAction.CashMovementRecorded);
        Assert.Equal(0, auditCount);

        var persistedShift = await verifyDb.Shifts.FirstAsync(s => s.Id == shift.Id);
        Assert.Equal(ShiftStatus.Open, persistedShift.Status);
    }

    [Fact]
    public async Task Record_Success_PersistsAuditRowWithCorrectActorAndEntityDetails()
    {
        var tenantId = Guid.NewGuid();
        await using var seedDb = NewDb(tenantId);
        var cashierId = await SeedUser(seedDb, tenantId);
        var shift = await SeedOpenShift(seedDb, tenantId, cashierId, cashierId);

        // Real AuditLogService (not TestAuditLog), so the persisted AuditLog
        // row itself - actor, action, entity reference, description - can be
        // verified. Mirrors Record_AuditInsertFails_RollsBackTheWholeMovementAtomically's
        // setup, but exercises the success path instead of injecting a failure.
        var tenant = new TestTenantContext { TenantId = tenantId };
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        await using var db = new BoutiqueDbContext(options, tenant);
        var user = new TestUserContext { UserId = cashierId, Role = "Cashier" };
        var realAudit = new AuditLogService(db, tenant, user, new HttpContextAccessor());
        var handler = new RecordCashMovement_Handler(db, tenant, user, realAudit);

        var result = await handler.Handle(
            new RecordCashMovement_Command
            {
                ShiftId = shift.Id,
                Type    = CashMovementType.PaidIn,
                Reason  = CashMovementReason.MiscDeposit,
                Amount  = 25.00m,
            },
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);

        // Built from the handler's own response fields, not a hardcoded
        // literal, so this does not depend on assuming a particular decimal
        // formatting/scale for Amount.
        var expectedDescription =
            $"Cash movement {result.Data!.Type} {result.Data.Amount} for shift {result.Data.ShiftId}. " +
            $"Reason {result.Data.Reason}.";

        // Verify with a fresh, uninstrumented DbContext that the audit row
        // was actually committed to the database, with the correct actor
        // and entity details.
        await using var verifyDb = NewDb(tenantId);
        var auditRow = await verifyDb.AuditLogs.SingleAsync(
            a => a.TenantId == tenantId && a.Action == AuditAction.CashMovementRecorded);

        Assert.Equal(tenantId, auditRow.TenantId);
        Assert.Equal(cashierId, auditRow.UserId);
        Assert.Equal("Cashier", auditRow.UserRole);
        Assert.Equal(AuditAction.CashMovementRecorded, auditRow.Action);
        Assert.Equal("CashMovement", auditRow.EntityType);
        Assert.NotNull(auditRow.EntityId);
        Assert.Equal(result.Data.CashMovementId, auditRow.EntityId!.Value);
        Assert.Equal(expectedDescription, auditRow.Description);
    }
}