using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Audit;
using BoutiquePOS.Domain.Entities.Billing;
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

public class CloseShift_Tests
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

    private static async Task<Shift> SeedOpenShift(
        BoutiqueDbContext db, Guid tenantId, Guid cashierId, decimal openingFloat = 500m)
    {
        var shift = new Shift
        {
            TenantId       = tenantId,
            StoreId        = Guid.NewGuid(),
            CashierUserId  = cashierId,
            OpenedByUserId = cashierId,
            OpenedAt       = DateTime.UtcNow,
            BusinessDate   = DateOnly.FromDateTime(DateTime.UtcNow),
            OpeningFloat   = openingFloat,
            Status         = ShiftStatus.Open,
            CreatedAt      = DateTime.UtcNow,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift;
    }

    private static CloseShift_Handler NewHandler(
        BoutiqueDbContext db, Guid tenantId, Guid userId, TestAuditLog audit, string role = "Cashier")
    {
        var tenant = new TestTenantContext { TenantId = tenantId };
        return new CloseShift_Handler(
            db,
            tenant,
            new TestUserContext { UserId = userId, Role = role },
            audit,
            new DailyReconciliationService(db, tenant));
    }

    [Fact]
    public async Task Close_NoMovements_ExpectedEqualsOpeningFloat()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);
        var audit = new TestAuditLog();
        var handler = NewHandler(db, tenantId, cashierId, audit);

        var result = await handler.Handle(new CloseShift_Command
        {
            ShiftId     = shift.Id,
            CountedCash = 500m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(500m, result.Data!.ExpectedCash);
        Assert.Equal(500m, result.Data.CountedCash);
        Assert.Equal(0m,   result.Data.Variance);
        Assert.Equal(1,    result.Data.Version);
        Assert.Equal(1,    audit.LogCount);
        Assert.Equal(AuditAction.ShiftClosed, audit.LastAction);

        var persisted = await db.Shifts.FirstAsync(s => s.Id == shift.Id);
        Assert.Equal(ShiftStatus.Closed, persisted.Status);
        Assert.NotNull(persisted.CurrentCloseId);
        Assert.NotNull(persisted.ClosedAt);
    }

    [Fact]
    public async Task Close_WithPaidIn_ExpectedIncludesMovement()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);
        db.CashMovements.Add(new CashMovement
        {
            TenantId         = tenantId,
            ShiftId          = shift.Id,
            Type             = CashMovementType.PaidIn,
            Reason           = CashMovementReason.MiscDeposit,
            Amount           = 50m,
            BusinessDate     = shift.BusinessDate,
            OccurredAt       = DateTime.UtcNow,
            RecordedByUserId = cashierId,
            CreatedAt        = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var result = await handler.Handle(new CloseShift_Command
        {
            ShiftId     = shift.Id,
            CountedCash = 550m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(550m, result.Data!.ExpectedCash);
        Assert.Equal(0m,   result.Data.Variance);
    }

    [Fact]
    public async Task Close_VarianceWithinLimit_SucceedsWithoutToken()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var result = await handler.Handle(new CloseShift_Command
        {
            ShiftId         = shift.Id,
            CountedCash     = 450m,
            VarianceReason  = "Short by 50",
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(500m, result.Data!.ExpectedCash);
        Assert.Equal(-50m, result.Data.Variance);
    }

    [Fact]
    public async Task Close_VarianceAboveLimitWithoutToken_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var result = await handler.Handle(new CloseShift_Command
        {
            ShiftId        = shift.Id,
            CountedCash    = 1000m,
            VarianceReason = "Big overage",
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Manager approval is required", result.Error);
    }
    [Fact]
    public async Task Close_VarianceAboveLimitWithValidToken_Succeeds()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);
        var tenant = new TestTenantContext { TenantId = tenantId };
        var svc = new DailyReconciliationService(db, tenant);
        var expected = await svc.ComputeExpectedCashAsync(shift.Id, CancellationToken.None);

        const decimal counted  = 1000m;
        const string  reason   = "Count error under review";
        var variance = counted - expected;
        var hash = ApprovalPayloadHasher.ComputeCashVarianceHash(
            shift.Id, expected, counted, variance, reason);

        var token = new ApprovalToken
        {
            TenantId          = tenantId,
            CashierUserId     = cashierId,
            ManagerUserId     = Guid.NewGuid(),
            Purpose           = ApprovalPurpose.CashVarianceException,
            IssuedAt          = DateTime.UtcNow,
            ExpiresAt         = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = hash,
            CreatedAt         = DateTime.UtcNow,
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();

        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());
        var result = await handler.Handle(new CloseShift_Command
        {
            ShiftId                 = shift.Id,
            CountedCash             = counted,
            VarianceReason          = reason,
            VarianceApprovalTokenId = token.Id,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(counted, result.Data!.CountedCash);

        var persistedToken = await db.ApprovalTokens.FirstAsync(t => t.Id == token.Id);
        Assert.NotNull(persistedToken.ConsumedAt);
        Assert.Equal("ShiftClose", persistedToken.ReferenceEntityType);
        Assert.Equal(result.Data.ShiftCloseId, persistedToken.ReferenceEntityId);
    }

    [Fact]
    public async Task Close_VarianceAboveLimitWithWrongPayloadToken_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);

        // Token bound to a DIFFERENT counted amount than the one we will submit.
        var hash = ApprovalPayloadHasher.ComputeCashVarianceHash(
            shift.Id, 500m, 999m, 499m, "different");
        var token = new ApprovalToken
        {
            TenantId          = tenantId,
            CashierUserId     = cashierId,
            ManagerUserId     = Guid.NewGuid(),
            Purpose           = ApprovalPurpose.CashVarianceException,
            IssuedAt          = DateTime.UtcNow,
            ExpiresAt         = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = hash,
            CreatedAt         = DateTime.UtcNow,
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();

        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());
        var result = await handler.Handle(new CloseShift_Command
        {
            ShiftId                 = shift.Id,
            CountedCash             = 1000m,
            VarianceReason          = "Count error",
            VarianceApprovalTokenId = token.Id,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("payload does not match", result.Error);

        var persistedToken = await db.ApprovalTokens.FirstAsync(t => t.Id == token.Id);
        Assert.Null(persistedToken.ConsumedAt);
    }

    [Fact]
    public async Task Close_SecondCloseOnClosedShift_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var first = await handler.Handle(new CloseShift_Command
        {
            ShiftId     = shift.Id,
            CountedCash = 500m,
        }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        var second = await handler.Handle(new CloseShift_Command
        {
            ShiftId     = shift.Id,
            CountedCash = 500m,
        }, CancellationToken.None);

        Assert.False(second.IsSuccess);
        Assert.Contains("already closed", second.Error);
    }

    [Fact]
    public async Task Close_ByDifferentCashier_IsForbiddenAndLeavesShiftUnchanged()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var ownerCashierId = await SeedUser(db, tenantId);
        var otherCashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, ownerCashierId, openingFloat: 500m);
        var audit = new TestAuditLog();
        var handler = NewHandler(db, tenantId, otherCashierId, audit);

        var result = await handler.Handle(new CloseShift_Command
        {
            ShiftId     = shift.Id,
            CountedCash = 500m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("shift_close_forbidden", result.Code);
        Assert.Equal(0, audit.LogCount);

        var persisted = await db.Shifts.FirstAsync(s => s.Id == shift.Id);
        Assert.Equal(ShiftStatus.Open, persisted.Status);
        Assert.Null(persisted.CurrentCloseId);
        Assert.Null(persisted.ClosedAt);
        Assert.Equal(0, await db.ShiftCloses.CountAsync(sc => sc.ShiftId == shift.Id));
    }

    [Fact]
    public async Task Close_ByManager_ForAnotherCashiersShift_Succeeds()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var managerId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);
        var handler = NewHandler(db, tenantId, managerId, new TestAuditLog(), role: "StoreManager");

        var result = await handler.Handle(new CloseShift_Command
        {
            ShiftId     = shift.Id,
            CountedCash = 500m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);

        var persisted = await db.Shifts.FirstAsync(s => s.Id == shift.Id);
        Assert.Equal(ShiftStatus.Closed, persisted.Status);
        Assert.Equal(managerId, persisted.ClosedByUserId);
    }

    // ------------------------------------------------------------------
    // Concurrency proof helpers. wait_event_type = 'Lock' alone only proves
    // "blocked on some lock" - confirming pg_blocking_pids(waiterPid) names
    // the specific blockerPid proves it's blocked by the exact connection
    // this test put the lock on.
    // ------------------------------------------------------------------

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

    // Exercises the real CloseShift_Handler end-to-end (unlike the Close-wins
    // test in RecordCashMovement_Tests.cs, which simulates the close) - this
    // is the full-workflow proof that a movement committed just ahead of a
    // close is actually counted, not just that locking occurs.
    [Fact]
    public async Task Close_WaitsForInFlightCashMovement_ThenIncludesItInExpectedCash()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);

        await using var dbB = NewDb(tenantId);
        await using var txB = await dbB.Database.BeginTransactionAsync();
        var pidB = await GetBackendPidAsync(dbB);
        await dbB.Shifts
            .FromSqlRaw("SELECT * FROM shifts WHERE \"Id\" = {0} AND \"TenantId\" = {1} FOR SHARE",
                shift.Id, tenantId)
            .IgnoreQueryFilters()
            .FirstAsync();
        dbB.CashMovements.Add(new CashMovement
        {
            TenantId         = tenantId,
            ShiftId          = shift.Id,
            Type             = CashMovementType.PaidIn,
            Reason           = CashMovementReason.MiscDeposit,
            Amount           = 30m,
            BusinessDate     = shift.BusinessDate,
            OccurredAt       = DateTime.UtcNow,
            RecordedByUserId = cashierId,
            CreatedAt        = DateTime.UtcNow,
        });
        await dbB.SaveChangesAsync();

        await using var dbA = NewDb(tenantId);
        var pidA = await GetBackendPidAsync(dbA);
        var closeTask = Task.Run(() =>
        {
            var handler = NewHandler(dbA, tenantId, cashierId, new TestAuditLog());
            return handler.Handle(new CloseShift_Command
            {
                ShiftId     = shift.Id,
                CountedCash = 530m,
            }, CancellationToken.None);
        });

        await WaitUntilBlockedByAsync(waiterPid: pidA, blockerPid: pidB, TimeSpan.FromSeconds(5));

        await txB.CommitAsync();

        var result = await closeTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(530m, result.Data!.ExpectedCash);
        Assert.Equal(0m, result.Data.Variance);
    }

    [Fact]
    public async Task Close_VarianceZeroStillRequiresNoReason()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var cashierId = await SeedUser(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, cashierId, openingFloat: 500m);
        var handler = NewHandler(db, tenantId, cashierId, new TestAuditLog());

        var result = await handler.Handle(new CloseShift_Command
        {
            ShiftId        = shift.Id,
            CountedCash    = 500m,
            VarianceReason = null,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(0m, result.Data!.Variance);
    }

    // ------------------------------------------------------------------
    // A02-F02: the audit record must commit atomically with the shift
    // close. This interceptor forces the audit insert itself to fail
    // (via EF Core's own SavingChangesAsync hook, fired before any SQL is
    // sent for this SaveChanges call) and proves the whole close rolls
    // back with it - not just that a failure returns an error Result.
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
    public async Task Close_AuditInsertFails_RollsBackTheWholeCloseAtomically()
    {
        var tenantId = Guid.NewGuid();
        await using var seedDb = NewDb(tenantId);
        var cashierId = await SeedUser(seedDb, tenantId);
        var shift = await SeedOpenShift(seedDb, tenantId, cashierId, openingFloat: 500m);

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
        var handler = new CloseShift_Handler(
            db, tenant, user, realAudit, new DailyReconciliationService(db, tenant));

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(
            new CloseShift_Command { ShiftId = shift.Id, CountedCash = 500m },
            CancellationToken.None));

        // The test is only meaningful if the interceptor actually fired. If this
        // is ever 0, the test above would be passing for the wrong reason (e.g.
        // some unrelated exception), so fail loudly rather than silently pass.
        Assert.Equal(1, interceptor.TriggerCount);

        // Verify persisted state with a fresh, uninstrumented DbContext.
        await using var verifyDb = NewDb(tenantId);
        var persistedShift = await verifyDb.Shifts.FirstAsync(s => s.Id == shift.Id);
        Assert.Equal(ShiftStatus.Open, persistedShift.Status);
        Assert.Null(persistedShift.CurrentCloseId);
        Assert.Null(persistedShift.ClosedAt);

        var closeCount = await verifyDb.ShiftCloses.CountAsync(c => c.ShiftId == shift.Id);
        Assert.Equal(0, closeCount);

        var auditCount = await verifyDb.AuditLogs
            .CountAsync(a => a.TenantId == tenantId && a.Action == AuditAction.ShiftClosed);
        Assert.Equal(0, auditCount);
    }

    [Fact]
    public async Task Close_Success_PersistsAuditRowWithCorrectActorAndEntityDetails()
    {
        var tenantId = Guid.NewGuid();
        await using var seedDb = NewDb(tenantId);
        var cashierId = await SeedUser(seedDb, tenantId);
        var shift = await SeedOpenShift(seedDb, tenantId, cashierId, openingFloat: 500m);

        // Real AuditLogService (not TestAuditLog), so the persisted AuditLog
        // row itself - actor, action, entity reference, description - can be
        // verified. Mirrors Close_AuditInsertFails_RollsBackTheWholeCloseAtomically's
        // setup, but exercises the success path instead of injecting a failure.
        var tenant = new TestTenantContext { TenantId = tenantId };
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        await using var db = new BoutiqueDbContext(options, tenant);
        var user = new TestUserContext { UserId = cashierId, Role = "Cashier" };
        var realAudit = new AuditLogService(db, tenant, user, new HttpContextAccessor());
        var handler = new CloseShift_Handler(
            db, tenant, user, realAudit, new DailyReconciliationService(db, tenant));

        var result = await handler.Handle(
            new CloseShift_Command { ShiftId = shift.Id, CountedCash = 500m },
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);

        // Built from the handler's own response fields, not a hardcoded
        // literal, so this does not depend on assuming a particular decimal
        // formatting/scale for ExpectedCash/CountedCash/Variance.
        var expectedDescription =
            $"Shift {shift.Id} closed v{result.Data!.Version}. Expected {result.Data.ExpectedCash}, " +
            $"counted {result.Data.CountedCash}, variance {result.Data.Variance}.";

        // Verify with a fresh, uninstrumented DbContext that the audit row
        // was actually committed to the database, with the correct actor
        // and entity details.
        await using var verifyDb = NewDb(tenantId);
        var auditRow = await verifyDb.AuditLogs.SingleAsync(
            a => a.TenantId == tenantId && a.Action == AuditAction.ShiftClosed);

        Assert.Equal(tenantId, auditRow.TenantId);
        Assert.Equal(cashierId, auditRow.UserId);
        Assert.Equal("Cashier", auditRow.UserRole);
        Assert.Equal(AuditAction.ShiftClosed, auditRow.Action);
        Assert.Equal("ShiftClose", auditRow.EntityType);
        Assert.NotNull(auditRow.EntityId);
        Assert.Equal(result.Data.ShiftCloseId, auditRow.EntityId!.Value);
        Assert.Equal(expectedDescription, auditRow.Description);
    }
}