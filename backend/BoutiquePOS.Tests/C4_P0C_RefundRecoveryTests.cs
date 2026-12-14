// C4 P0-C recovery correction (24 Nov 2026) - regression tests for the two
// defects found during the manual walkthrough against INV/26-27/0006:
//
//   1. RefundReservationSweeper.SweepAsync used to run on the caller's own
//      ambient DbContext/transaction, so a stale reservation's Pending ->
//      Unknown transition was only as durable as whatever the calling
//      handler did afterward - an unrelated, perfectly ordinary failure
//      return elsewhere in that handler (never reaching CommitAsync) could
//      silently roll the sweep's own work back too.
//   2. SettleRefund_Handler's failure-cleanup branches called the
//      independent-connection ClearAttemptAsync BEFORE rolling back (or
//      while nested inside a caller's own, not-yet-resolved transaction),
//      which could deadlock that independent connection against the lock
//      the handler's own still-open transaction held on the very same row -
//      exactly the Npgsql timeout the walkthrough observed.
//
// See IRefundReservationAttemptTracker, RefundReservationSweeper, and the
// "C4 P0-C recovery correction (24 Nov 2026)" comments in SettleRefund_Handler.

using System.Data.Common;
using BoutiquePOS.Application;
using BoutiquePOS.Application.Common.Exceptions;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Application.Features.Returns.GetReturnById;
using BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund;
using BoutiquePOS.Application.Features.Returns.SettleRefund;
using BoutiquePOS.Application.Features.Returns.SettleReturnRefunds;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class C4_P0C_RefundRecoveryTests
{
    private static (string Cs, string Suffix) GetConfig()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        var b = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(string.Equals("boutiquepos_c1", b.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return (cs!, Guid.NewGuid().ToString("N")[..8]);
    }

    private static TenantContext NewTenant(Guid tid, string suffix)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "c4-recovery-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
        => new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));

    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    // C4 P0-C correction (26 Nov 2026): signals the instant a DbContext built
    // with this interceptor actually issues a command to Postgres - not when
    // the caller invokes a method on it. Used so ConcurrentSweep_... below can
    // tie settlementInFlight to real database activity on the settlement
    // handler's own connection, instead of to C# call-sequencing on the test
    // thread, which has no happens-before relationship with the independently
    // running sweep loop.
    private sealed class SignalOnFirstCommandInterceptor : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _signal;
        private int _armed;

        public SignalOnFirstCommandInterceptor(TaskCompletionSource signal) => _signal = signal;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        private void SignalIfArmed()
        {
            if (Volatile.Read(ref _armed) == 1)
                _signal.TrySetResult();
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            SignalIfArmed();
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            SignalIfArmed();
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
    // Minimal MediatR setup so SettleRefund_Handler can dispatch RecordRefund_Handler.
    // Mirrors SettleRefund_CostLayerTests.BuildMediator.
    private static IMediator BuildMediator(BoutiqueDbContext db, TenantContext tenant, ICurrentUserContext user)
    {
        TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId).GetAwaiter().GetResult(); // C4 P0-6
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(tenant);
        services.AddSingleton<ICurrentUserContext>(user);
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<SettleRefund_Handler>());
        services.AddScoped<IStoreCreditService, StoreCreditService>();
        services.AddScoped<IRefundReservationAttemptTracker>(_ => new RefundReservationAttemptTracker(db.Database.GetConnectionString()!));
        var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IMediator>();
    }

    // Test double for IAuditLogService: captures staged LogInTransaction calls.
    private sealed class TestAuditLogService : IAuditLogService
    {
        public List<(AuditAction Action, string EntityType, string Description, Guid? EntityId)> Calls { get; } = new();

        public Task LogAsync(
            AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default)
        {
            Calls.Add((action, entityType, description, entityId));
            return Task.CompletedTask;
        }

        public void LogInTransaction(
            AuditAction action, string entityType, string description, Guid? entityId = null)
        {
            Calls.Add((action, entityType, description, entityId));
        }
    }

    // Full MediatR + FluentValidation pipeline helper (Phase 1 Item D).
    // Uses services.AddApplication() to wire the production DI pipeline registration
    // (MediatR + FluentValidation validators + ValidationBehaviour<,>) without duplication.
    private static IMediator BuildPipelineMediator(BoutiqueDbContext db, TenantContext tenant, ICurrentUserContext user, TestAuditLogService? audit = null)
    {
        TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId).GetAwaiter().GetResult();
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(tenant);
        services.AddSingleton<ICurrentUserContext>(user);
        if (audit is not null)
            services.AddSingleton<IAuditLogService>(audit);
        else
            services.AddScoped<IAuditLogService, TestAuditLogService>();
        services.AddScoped<IStoreCreditService, StoreCreditService>();
        services.AddScoped<IRefundReservationAttemptTracker>(_ => new RefundReservationAttemptTracker(db.Database.GetConnectionString()!));
        services.AddApplication();
        var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IMediator>();
    }

    // Seeds one reservation on its own sale return. Mirrors
    // SettleRefund_CostLayerTests.SeedReservation.
    private static async Task<(Guid ReservationId, Guid SaleReturnId, Guid SaleReturnItemId)>
        SeedReservation(
            BoutiqueDbContext db, Guid tid, string suffix,
            DateTime reservedAt,
            RefundReservationState state = RefundReservationState.Pending,
            DateTime? settlementAttemptedAt = null)
    {
        var category = new Domain.Entities.Catalog.Category { TenantId = tid, Name = "C4RecoveryCat-" + suffix };
        var product = new Domain.Entities.Catalog.Product
        {
            TenantId = tid, Name = "C4RecoveryProd-" + suffix,
            ProductCode = "C4RECOVERY-" + suffix, CategoryId = category.Id, GstRate = 18m, IsActive = true
        };
        var variant = new Domain.Entities.Catalog.ProductVariant
        {
            TenantId = tid, ProductId = product.Id,
            Sku = "C4RECOVERY-SKU-" + suffix, SellingPrice = 100m, IsActive = true
        };
        var stock = new InventoryStock
        {
            TenantId = tid, ProductVariantId = variant.Id,
            QuantityOnHand = 0m, LastUpdatedAt = DateTime.UtcNow
        };
        var sale = new Sale
        {
            TenantId = tid, CashierUserId = Guid.NewGuid(),
            SubTotal = 300m, ItemDiscountTotal = 0m, InvoiceDiscountAmount = 0m,
            TaxableTotal = 300m, GstTotal = 0m, GrandTotal = 300m
        };
        var saleItem = new SaleItem
        {
            TenantId = tid, SaleId = sale.Id, ProductVariantId = variant.Id,
            Quantity = 3m, UnitPrice = 100m, LineTotal = 300m,
            UnitCostSnapshot = 60m, GstRate = 18m, GstAmount = 0m,
            TaxableAmount = 300m, TaxInclusiveSnapshot = false
        };
        var saleReturn = new SaleReturn
        {
            TenantId = tid, OriginalSaleId = sale.Id,
            ReturnReason = "C4 recovery test " + suffix,
            Status = ReturnStatus.Pending,
            TotalRefundableAmount = 200m,
            ProcessedByUserId = Guid.NewGuid()
        };
        var returnItem = new SaleReturnItem
        {
            TenantId = tid, SaleReturnId = saleReturn.Id, OriginalSaleItemId = saleItem.Id,
            ProductVariantId = variant.Id, ReturnQuantity = 2m,
            UnitPrice = 100m, LineTotal = 200m
        };
        var reservation = new RefundReservation
        {
            TenantId = tid, SaleReturnItemId = returnItem.Id,
            ReservedQuantity = 2m, ReservedAmount = 200m,
            State = state, ReservedAt = reservedAt,
            SettlementAttemptedAt = settlementAttemptedAt
        };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(stock);
        db.Sales.Add(sale);
        db.SaleItems.Add(saleItem);
        db.SaleReturns.Add(saleReturn);
        db.SaleReturnItems.Add(returnItem);
        db.RefundReservations.Add(reservation);
        await db.SaveChangesAsync();
        return (reservation.Id, saleReturn.Id, returnItem.Id);
    }

    // Seeds two reservations on ONE sale return, for SettleReturnRefunds_Handler.
    // Mirrors SettleRefund_CostLayerTests.SeedTwoLineReturn.
    private static async Task<(Guid SaleReturnId, Guid Reservation1Id, Guid Reservation2Id)>
        SeedTwoLineReturn(BoutiqueDbContext db, Guid tid, string suffix)
    {
        var category = new Domain.Entities.Catalog.Category { TenantId = tid, Name = "C4RecoveryAggCat-" + suffix };
        var product = new Domain.Entities.Catalog.Product
        {
            TenantId = tid, Name = "C4RecoveryAggProd-" + suffix,
            ProductCode = "C4RECAGG-" + suffix, CategoryId = category.Id, GstRate = 18m, IsActive = true
        };
        var variant = new Domain.Entities.Catalog.ProductVariant
        {
            TenantId = tid, ProductId = product.Id,
            Sku = "C4RECAGG-SKU-" + suffix, SellingPrice = 100m, IsActive = true
        };
        var stock = new InventoryStock
        {
            TenantId = tid, ProductVariantId = variant.Id,
            QuantityOnHand = 0m, LastUpdatedAt = DateTime.UtcNow
        };
        var sale = new Sale
        {
            TenantId = tid, CashierUserId = Guid.NewGuid(),
            SubTotal = 600m, ItemDiscountTotal = 0m, InvoiceDiscountAmount = 0m,
            TaxableTotal = 600m, GstTotal = 0m, GrandTotal = 600m
        };
        var saleItem1 = new SaleItem
        {
            TenantId = tid, SaleId = sale.Id, ProductVariantId = variant.Id,
            Quantity = 3m, UnitPrice = 100m, LineTotal = 300m,
            UnitCostSnapshot = 60m, GstRate = 18m, GstAmount = 0m,
            TaxableAmount = 300m, TaxInclusiveSnapshot = false
        };
        var saleItem2 = new SaleItem
        {
            TenantId = tid, SaleId = sale.Id, ProductVariantId = variant.Id,
            Quantity = 3m, UnitPrice = 100m, LineTotal = 300m,
            UnitCostSnapshot = 60m, GstRate = 18m, GstAmount = 0m,
            TaxableAmount = 300m, TaxInclusiveSnapshot = false
        };
        var saleReturn = new SaleReturn
        {
            TenantId = tid, OriginalSaleId = sale.Id,
            ReturnReason = "C4 recovery aggregate test " + suffix,
            Status = ReturnStatus.Pending,
            TotalRefundableAmount = 400m,
            ProcessedByUserId = Guid.NewGuid()
        };
        var retItem1 = new SaleReturnItem
        {
            TenantId = tid, SaleReturnId = saleReturn.Id, OriginalSaleItemId = saleItem1.Id,
            ProductVariantId = variant.Id, ReturnQuantity = 2m,
            UnitPrice = 100m, LineTotal = 200m
        };
        var retItem2 = new SaleReturnItem
        {
            TenantId = tid, SaleReturnId = saleReturn.Id, OriginalSaleItemId = saleItem2.Id,
            ProductVariantId = variant.Id, ReturnQuantity = 2m,
            UnitPrice = 100m, LineTotal = 200m
        };
        var res1 = new RefundReservation
        {
            TenantId = tid, SaleReturnItemId = retItem1.Id,
            ReservedQuantity = 2m, ReservedAmount = 200m,
            State = RefundReservationState.Pending, ReservedAt = DateTime.UtcNow
        };
        var res2 = new RefundReservation
        {
            TenantId = tid, SaleReturnItemId = retItem2.Id,
            ReservedQuantity = 2m, ReservedAmount = 200m,
            State = RefundReservationState.Pending, ReservedAt = DateTime.UtcNow
        };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(stock);
        db.Sales.Add(sale);
        db.SaleItems.Add(saleItem1);
        db.SaleItems.Add(saleItem2);
        db.SaleReturns.Add(saleReturn);
        db.SaleReturnItems.Add(retItem1);
        db.SaleReturnItems.Add(retItem2);
        db.RefundReservations.Add(res1);
        db.RefundReservations.Add(res2);
        await db.SaveChangesAsync();
        return (saleReturn.Id, res1.Id, res2.Id);
    }

    // Forces RecordRefund_Handler's "already recorded" guard to fire for a given
    // reservation, deterministically, without depending on shift/amount edge
    // cases - so the resulting SettleRefund_Handler failure happens AFTER its own
    // ExecuteUpdateAsync has already flipped the row to Settled inside its own
    // still-open transaction. That is exactly the window the original deadlock
    // lived in (see SettleRefund_Handler's `!refundResult.IsSuccess` branch).
    private static async Task SeedDuplicateRefundTransactionAsync(
        BoutiqueDbContext db, Guid tid, Guid saleReturnId, Guid reservationId)
    {
        db.RefundTransactions.Add(new RefundTransaction
        {
            TenantId = tid,
            SaleReturnId = saleReturnId,
            RefundReservationId = reservationId,
            RefundMode = PaymentMode.Cash,
            RefundAmount = 1m,
            ProcessedByUserId = Guid.NewGuid(),
            ConfirmationStatus = RefundConfirmationStatus.Confirmed,
            ConfirmedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    // ------------------------------------------------------------------
    // 1. Stale-attempt sweep durability
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task Sweep_LeavesOldPendingReservation_WhenNoSettlementAttemptWasMade()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddMinutes(-5),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: null);

        var tracker = new RefundReservationAttemptTracker(cs);

        var swept = await RefundReservationSweeper.SweepAsync(
            tracker, tid, CancellationToken.None);

        db.ChangeTracker.Clear();

        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);

        Assert.Equal(0, swept);
        Assert.Equal(RefundReservationState.Pending, after.State);
        Assert.Null(after.SettlementAttemptedAt);
        Assert.Null(after.ResolvedAt);
    }

    [PostgreSqlC1Fact]
    public async Task StaleAttempt_SweptToUnknown_SurvivesAnUnrelatedTransactionRollback()
    {
        // Proves the core fix: the sweep's Pending -> Unknown write is no longer
        // part of whatever ambient transaction happens to be open when it runs.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-5),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: DateTime.UtcNow.AddSeconds(-70));

        var tracker = new RefundReservationAttemptTracker(cs);

        // Open an ambient transaction on a SEPARATE context/connection (standing
        // in for "whatever handler happens to be mid-call"), run the sweep
        // (independent connection, auto-committed instantly), then roll the
        // ambient transaction back. Before the fix, the sweep ran ON this kind
        // of ambient transaction and would have been undone by the rollback.
        await using var ambientDb = NewDb(cs, tid, suffix);
        await using var ambientTx = await ambientDb.Database.BeginTransactionAsync();

        var swept = await RefundReservationSweeper.SweepAsync(tracker, tid, CancellationToken.None);
        Assert.True(swept >= 1, "Sweep should have transitioned at least one row.");

        // Some unrelated write inside the ambient transaction, then abandon it.
        ambientDb.Categories.Add(new Domain.Entities.Catalog.Category { TenantId = tid, Name = "unrelated-" + suffix });
        await ambientDb.SaveChangesAsync();
        await ambientTx.RollbackAsync();

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Unknown, after.State);
        Assert.Null(after.ResolvedAt);
    }

    // ------------------------------------------------------------------
    // 1b. Tenant isolation
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task Sweep_ScopedToTenant_DoesNotTransition_AnotherTenantsStaleReservation()
    {
        // The raw-SQL sweep bypasses EF's global per-tenant query filter
        // entirely, so it must enforce TenantId itself. This proves it does:
        // sweeping tenant A's stale attempt must not touch tenant B's, even
        // though both rows match every other predicate identically.
        var (cs, suffixA) = GetConfig();
        var (_, suffixB) = GetConfig();
        var tidA = Guid.NewGuid();
        var tidB = Guid.NewGuid();
        await using var dbA = NewDb(cs, tidA, suffixA);
        await using var dbB = NewDb(cs, tidB, suffixB);

        var (reservationIdA, _, _) = await SeedReservation(
            dbA, tidA, suffixA,
            reservedAt: DateTime.UtcNow.AddSeconds(-5),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: DateTime.UtcNow.AddSeconds(-70));

        var (reservationIdB, _, _) = await SeedReservation(
            dbB, tidB, suffixB,
            reservedAt: DateTime.UtcNow.AddSeconds(-5),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: DateTime.UtcNow.AddSeconds(-70));

        var tracker = new RefundReservationAttemptTracker(cs);
        var swept = await RefundReservationSweeper.SweepAsync(tracker, tidA, CancellationToken.None);
        Assert.True(swept >= 1, "Sweep should have transitioned at least tenant A's row.");

        dbA.ChangeTracker.Clear();
        var afterA = await dbA.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationIdA);
        Assert.Equal(RefundReservationState.Unknown, afterA.State);

        dbB.ChangeTracker.Clear();
        var afterB = await dbB.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationIdB);
        Assert.Equal(RefundReservationState.Pending, afterB.State); // untouched - different tenant
    }

    // ------------------------------------------------------------------
    // 1c. GetReturnById_Handler must itself sweep - Return Detail is the only
    // screen that shows the manager-resolution UI, which is gated on
    // State == Unknown, and nothing else promotes a reservation to Unknown
    // just from loading this page (C4 P0-C correction, 27 Nov 2026).
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task GetReturnById_SweepsStaleAttempt_ReservationShowsAsUnknown()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);

        var (reservationId, saleReturnId, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddMinutes(-2),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: DateTime.UtcNow.AddSeconds(-70));

        var tracker = new RefundReservationAttemptTracker(cs);
        var handler = new GetReturnById_Handler(db, tenant, tracker);

        var result = await handler.Handle(
            new GetReturnById_Query { ReturnId = saleReturnId }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        var reservation = Assert.Single(result.Data!.Reservations, r => r.RefundReservationId == reservationId);
        Assert.Equal(RefundReservationState.Unknown, reservation.State);
        Assert.Null(reservation.ResolvedAt); // Unknown is unresolved, not resolved

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Unknown, after.State);
    }

    [PostgreSqlC1Fact]
    public async Task GetReturnById_LeavesIdlePendingReservation_WhenNoSettlementAttemptWasEverMade()
    {
        // The sweep GetReturnById_Handler now performs must still honour the
        // same contract as everywhere else: a reservation nobody has tried to
        // settle (SettlementAttemptedAt is null) stays Pending indefinitely,
        // however old ReservedAt is, and must never require manager
        // investigation just because a return's detail page was loaded.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);

        var (reservationId, saleReturnId, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddMinutes(-2),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: null);

        var tracker = new RefundReservationAttemptTracker(cs);
        var handler = new GetReturnById_Handler(db, tenant, tracker);

        var result = await handler.Handle(
            new GetReturnById_Query { ReturnId = saleReturnId }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        var reservation = Assert.Single(result.Data!.Reservations, r => r.RefundReservationId == reservationId);
        Assert.Equal(RefundReservationState.Pending, reservation.State);

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Pending, after.State);
        Assert.Null(after.SettlementAttemptedAt);
    }

    // ------------------------------------------------------------------
    // 2. Direct settlement failure cleanup (the original deadlock)
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task SettleRefund_FailureAfterStateTransition_RollsBackCleanly_NoDeadlock()
    {
        // Reproduces the exact window the 24 Nov walkthrough hit: ExecuteUpdateAsync
        // has already flipped the reservation to Settled inside SettleRefund_Handler's
        // own transaction, then RecordRefund_Command fails. Before the fix, the
        // handler's own ClearAttemptAsync call here would block on the lock its own
        // transaction still held, until Npgsql's command timeout fired.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (reservationId, saleReturnId, _) = await SeedReservation(
            db, tid, suffix, reservedAt: DateTime.UtcNow);

        // Force RecordRefund_Handler's duplicate-refund guard to fire AFTER
        // SettleRefund_Handler's own ExecuteUpdateAsync has already run.
        await SeedDuplicateRefundTransactionAsync(db, tid, saleReturnId, reservationId);

        var handler = new SettleRefund_Handler(db, tenant, user, mediator, new RefundReservationAttemptTracker(cs));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await handler.Handle(
            new SettleRefund_Command { RefundReservationId = reservationId, RefundMode = PaymentMode.Cash },
            CancellationToken.None);
        sw.Stop();

        Assert.False(result.IsSuccess);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10),
            $"Handle() took {sw.Elapsed} - should fail fast, not block on its own lock.");

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Pending, after.State); // rolled back
        Assert.Null(after.SettlementAttemptedAt); // cleared after rollback released the lock
    }

    // ------------------------------------------------------------------
    // 2b. Concurrent settle-vs-settle race: attempt-claim-stage outcome
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task SettleRefund_ConcurrentSettleRace_LoserFailsAtAttemptClaimStage()
    {
        // C4 corrective (30 Nov 2026): renamed and re-targeted from
        // SettleRefund_RowsAffectedZero_ConcurrentSettleRace_LoserFailsCleanlyWithCurrentState.
        // That name and its original assertion (loser reaches rowsAffected == 0 and
        // reports "current state is Settled") described a regression test for the
        // reviewer-directed reorder (24 Nov 2026) in the rowsAffected != 1 branch.
        // As of the attempt-ownership guard (commit d00fb9f), MarkAttemptStartedAsync's
        // result is actually checked rather than discarded, and it is itself a
        // single-row-locked write that always resolves strictly before either racer
        // reaches ExecuteUpdateAsync. So for two genuinely concurrent
        // SettleRefund_Handler.Handle() calls against the SAME Pending reservation,
        // the loser now always fails at the earlier attempt-claim gate, not at
        // rowsAffected == 0 - this test proves THAT outcome specifically. It does
        // NOT exercise the rowsAffected != 1 branch or the reviewer-directed reorder
        // fix; that coverage is pending a separate test (not yet approved) that
        // forces a genuine state change between one handler's own read and write.
        //
        // This still drives two concurrent SettleRefund_Handler.Handle() calls against
        // the SAME Pending reservation - a genuine settle-vs-settle race, no mocking -
        // so one of them is guaranteed to lose the real single-row-locked
        // MarkAttemptStartedAsync race for real. Each racer needs its own DbContext -
        // DbContext is not safe for concurrent use - but all racers (and the shared
        // tracker) point at the same physical connection string.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var seedDb = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            seedDb, tid, suffix, reservedAt: DateTime.UtcNow);

        await using var dbA = NewDb(cs, tid, suffix);
        var userA = new TestUserContext();
        var mediatorA = BuildMediator(dbA, tenant, userA);
        var sharedTracker = new TwoPartyBarrierAttemptTracker(new RefundReservationAttemptTracker(cs));
        var handlerA = new SettleRefund_Handler(dbA, tenant, userA, mediatorA, sharedTracker);

        await using var dbB = NewDb(cs, tid, suffix);
        var userB = new TestUserContext();
        var mediatorB = BuildMediator(dbB, tenant, userB);
        var handlerB = new SettleRefund_Handler(dbB, tenant, userB, mediatorB, sharedTracker);

        var command = new SettleRefund_Command { RefundReservationId = reservationId, RefundMode = PaymentMode.Cash };

        var taskA = handlerA.Handle(command, CancellationToken.None);
        var taskB = handlerB.Handle(command, CancellationToken.None);
        var results = await Task.WhenAll(taskA, taskB);

        // Exactly one of the two concurrent attempts wins the race; the other must
        // fail CLEANLY (no exception surfaced through Task.WhenAll) with a message
        // describing the reservation's current (now-Settled) state - proving the
        // reordered rowsAffected != 1 branch reads and reports state correctly
        // without throwing against a just-rolled-back transaction.
        Assert.Equal(1, results.Count(r => r.IsSuccess));
        Assert.Equal(1, results.Count(r => !r.IsSuccess));

        var loserError = results.Single(r => !r.IsSuccess).Error;
        // The loser now fails at the attempt-claim gate (SettleRefund_Handler's
        // MarkAttemptStartedAsync check), before ever reaching ExecuteUpdateAsync -
        // see the renamed-test comment above for why.
        Assert.Equal("Refund reservation is already being settled or is no longer Pending.", loserError);

        seedDb.ChangeTracker.Clear();
        var after = await seedDb.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Settled, after.State);
    }

    // Test-only interceptor (30 Nov 2026, C4 P0-C item 4): pauses the handler's
    // DbContext immediately before its reservation state-transition UPDATE is
    // sent to Postgres, so the test can inject a genuine concurrent state change
    // from an independent connection between the handler's own read and write.
    //
    // ExecuteUpdateAsync compiles to a NonQueryExpression (EF Core: "the result
    // of a non-query expression is typically the number of rows affected"),
    // executed via IRelationalCommand.ExecuteNonQueryAsync - the ADO.NET
    // DbCommand.ExecuteNonQueryAsync() path, since this UPDATE has no RETURNING
    // clause and EF only needs the affected-row count back. The interceptor hook
    // documented as wrapping exactly that call is NonQueryExecutingAsync ("Called
    // just before EF intends to call ExecuteNonQueryAsync()") - NOT
    // ReaderExecutingAsync, which is what the existing SignalOnFirstCommandInterceptor
    // above uses because its own target is a plain SELECT. Confirmed against the
    // EF Core 10.0.14 API docs before writing this, per review requirement.
    //
    // Matches on command text as well as being the first NonQueryExecutingAsync
    // call on this handler's own DbContext, so a future change to the handler's
    // shape (e.g. an earlier write statement) can't make this silently gate the
    // wrong command and produce a false pass.
    private sealed class PauseBeforeReservationUpdateInterceptor : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reachedGate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseGate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _armed;
        private int _matchedCount;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);
        public Task ReachedGate => _reachedGate.Task;
        public int MatchedCount => Volatile.Read(ref _matchedCount);
        public void Release() => _releaseGate.TrySetResult();

        private static bool IsTargetCommand(DbCommand command) =>
            command.CommandText.Contains("\"RefundReservations\"", StringComparison.Ordinal) &&
            command.CommandText.Contains("UPDATE", StringComparison.OrdinalIgnoreCase);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref _armed) == 1 && IsTargetCommand(command))
            {
                Interlocked.Increment(ref _matchedCount);
                _reachedGate.TrySetResult();
                await _releaseGate.Task.WaitAsync(cancellationToken);
            }
            return await base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [PostgreSqlC1Fact]
    public async Task SettleRefund_RowsAffectedZero_StateChangesBetweenReadAndWrite_LoserFailsCleanlyWithCurrentState()
    {
        // C4 P0-C item 4 (30 Nov 2026): genuine regression test for the
        // rowsAffected != 1 branch, now that a second live SettleRefund_Handler can
        // no longer reach it (see SettleRefund_ConcurrentSettleRace_LoserFailsAtAttemptClaimStage
        // above - its loser now always fails earlier, at the attempt-claim gate).
        // This test forces a genuine state change from an INDEPENDENT connection
        // between the handler's own read (and successful attempt claim) and its own
        // conditional ExecuteUpdateAsync, so rowsAffected == 0 happens for real - not
        // simulated via a mock or a weakened guard.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var seedDb = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            seedDb, tid, suffix, reservedAt: DateTime.UtcNow);

        var gateInterceptor = new PauseBeforeReservationUpdateInterceptor();
        await using var db = new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>()
                .UseNpgsql(cs)
                .AddInterceptors(gateInterceptor)
                .Options,
            NewTenant(tid, suffix));
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);
        var tracker = new RefundReservationAttemptTracker(cs);
        var handler = new SettleRefund_Handler(db, tenant, user, mediator, tracker);

        gateInterceptor.Arm();
        var settlementTask = handler.Handle(
            new SettleRefund_Command { RefundReservationId = reservationId, RefundMode = PaymentMode.Cash },
            CancellationToken.None);

        try
        {
            // Prove we actually intercepted the handler's own reservation UPDATE, not
            // some unrelated statement or nothing at all - fail clearly rather than
            // silently passing if the handler's shape changes and this interceptor
            // stops matching anything.
            var reachedInTime = await Task.WhenAny(gateInterceptor.ReachedGate, Task.Delay(TimeSpan.FromSeconds(5)))
                == gateInterceptor.ReachedGate;
            Assert.True(reachedInTime,
                "Interceptor never observed the handler's reservation UPDATE within 5 seconds - " +
                "the handler's command shape may have changed; this test would otherwise hang.");
            Assert.Equal(1, gateInterceptor.MatchedCount);

            // Requirement: independently verify the attempt marker is set BEFORE we
            // simulate the race, on a connection separate from the paused handler's
            // own DbContext.
            await using (var checkConn = new NpgsqlConnection(cs))
            {
                await checkConn.OpenAsync();
                await using var checkCmd = checkConn.CreateCommand();
                checkCmd.CommandText =
                    "SELECT \"SettlementAttemptedAt\" FROM \"RefundReservations\" WHERE \"Id\" = @id";
                checkCmd.Parameters.AddWithValue("id", reservationId);
                var attemptedAt = await checkCmd.ExecuteScalarAsync();
                Assert.NotNull(attemptedAt);
            }

            // Simulate a different, real, concurrent actor completing settlement on
            // this same reservation via an independent connection - the same
            // raw-SQL-on-a-second-connection pattern RecordCashMovement_Tests already
            // uses for its "Close wins" simulation. Touches exactly the columns the
            // handler's own ExecuteUpdateAsync would have touched, so the resulting
            // row is indistinguishable from a real competing settlement. Deliberately
            // does NOT touch SettlementAttemptedAt - that belongs to the attempt
            // tracker's own bookkeeping, not the state transition, and leaving it
            // alone is what lets the paused handler's own later ClearAttemptAsync
            // (keyed on the exact attemptedAt it itself recorded) match and clear it.
            var otherUserId = Guid.NewGuid();
            var resolvedAt = DateTime.UtcNow;
            int externalRowsAffected;
            await using (var raceConn = new NpgsqlConnection(cs))
            {
                await raceConn.OpenAsync();
                await using var raceCmd = raceConn.CreateCommand();
                raceCmd.CommandText =
                    "UPDATE \"RefundReservations\" SET \"State\" = 'Settled', \"ResolvedAt\" = @resolvedAt, " +
                    "\"ResolvedByUserId\" = @resolvedBy " +
                    "WHERE \"Id\" = @id AND \"TenantId\" = @tenantId AND \"State\" = 'Pending'";
                raceCmd.Parameters.AddWithValue("resolvedAt", resolvedAt);
                raceCmd.Parameters.AddWithValue("resolvedBy", otherUserId);
                raceCmd.Parameters.AddWithValue("id", reservationId);
                raceCmd.Parameters.AddWithValue("tenantId", tid);
                externalRowsAffected = await raceCmd.ExecuteNonQueryAsync();
            }
            // Requirement: the external UPDATE must itself have affected exactly one
            // row - proves the independent connection's write genuinely changed the
            // row, rather than this test silently asserting against a no-op.
            Assert.Equal(1, externalRowsAffected);

            gateInterceptor.Release();
            var result = await settlementTask;

            Assert.False(result.IsSuccess);
            Assert.Contains("current state is Settled", result.Error);

            seedDb.ChangeTracker.Clear();
            var after = await seedDb.RefundReservations
                .IgnoreQueryFilters()
                .SingleAsync(r => r.Id == reservationId);
            Assert.Equal(RefundReservationState.Settled, after.State);
            // Final persisted ResolvedByUserId identifies the EXTERNAL actor's write
            // as the one that won, not the paused handler's own (which never executed
            // its UPDATE with a matching WHERE State == Pending once released).
            Assert.Equal(otherUserId, after.ResolvedByUserId);
            // Requirement: attempt marker cleared once the handler completes its own
            // rowsAffected != 1 recovery branch (rollback + ClearAttemptAsync).
            Assert.Null(after.SettlementAttemptedAt);

            // No unintended effects: no refund transaction and no audit record for
            // this failed settlement, scoped to this reservation/tenant.
            Assert.Equal(0, await seedDb.RefundTransactions
                .CountAsync(t => t.RefundReservationId == reservationId));
            Assert.Equal(0, await seedDb.AuditLogs
                .IgnoreQueryFilters()
                .CountAsync(a => a.TenantId == tid));
        }
        finally
        {
            // Gate cleanup (mandatory safeguard): never leave the handler task
            // blocked on the gate if anything above throws (a failed assertion, a
            // timeout, or the external SQL operation itself failing). Release
            // unconditionally, then observe the task so a faulted/cancelled handler
            // doesn't surface as an unobserved task exception later, and so a true
            // hang doesn't block the test run forever.
            gateInterceptor.Release();
            try
            {
                await settlementTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch
            {
                // Already reporting the primary failure (if any) via the assertion
                // above; swallow here so cleanup itself never masks it or throws a
                // second, unrelated error out of the finally block.
            }
        }
    }

    // ------------------------------------------------------------------
    // 3. Nested transaction behaviour through SettleReturnRefunds_Handler
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task SettleReturnRefunds_SecondLineFails_WholeReturnRollsBack_NoDeadlock()
    {
        // SettleReturnRefunds_Handler owns the outer transaction; the nested
        // SettleRefund_Handler calls it makes join that transaction (their own
        // local `transaction` variable is null). Before the fix, a failure on the
        // second line risked the same deadlock as test 2, but with no local
        // transaction to roll back at the inner handler's own level.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (saleReturnId, res1Id, res2Id) = await SeedTwoLineReturn(db, tid, suffix);

        // Force the SECOND reservation's settlement to fail once it's reached.
        await SeedDuplicateRefundTransactionAsync(db, tid, saleReturnId, res2Id);

        var handler = new SettleReturnRefunds_Handler(db, tenant, mediator, new RefundReservationAttemptTracker(cs));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await handler.Handle(
            new SettleReturnRefunds_Command { SaleReturnId = saleReturnId, RefundMode = PaymentMode.Cash },
            CancellationToken.None);
        sw.Stop();

        Assert.False(result.IsSuccess);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10),
            $"Handle() took {sw.Elapsed} - should fail fast, not block on its own lock.");

        db.ChangeTracker.Clear();
        var reservations = await db.RefundReservations
            .IgnoreQueryFilters()
            .Where(r => r.Id == res1Id || r.Id == res2Id)
            .ToListAsync();
        Assert.All(reservations, r => Assert.Equal(RefundReservationState.Pending, r.State));
        var anyRefundRows = await db.RefundTransactions
            .IgnoreQueryFilters()
            .CountAsync(t => t.RefundReservationId == res1Id);
        Assert.Equal(0, anyRefundRows); // the first line's settlement rolled back too
    }

    // ------------------------------------------------------------------
    // 4. Concurrent settlement/sweep safety
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task ConcurrentSweep_DoesNotInterfereWith_InFlightFreshSettlement()
    {
        // A fresh (non-stale) settlement must succeed even while the real sweep
        // runs concurrently against the same tenant - the sweep's WHERE clause
        // excludes anything under the 60s threshold, so there should be no
        // interference, and the two no longer share a connection/transaction.
        //
        // C4 corrective (30 Nov 2026): replaces the previous flag-polling design
        // (a background sweep loop racing a settlementInFlight flag, checked on
        // both sides of each poll) with deterministic construction instead of
        // detection. That design intermittently failed under full-suite load with
        // "Sweep loop never observed settlement as in-flight - no proven overlap."
        // - not because the sweep ever actually interfered (its WHERE clause
        // structurally cannot match a reservation whose SettlementAttemptedAt is
        // only moments old, independent of any timing), but because detecting a
        // real overlap via periodic polling of two independently-scheduled
        // continuations is a sampling/aliasing problem: thread-pool and
        // connection-pool contention from the rest of the suite can delay either
        // continuation enough that no 5ms-cadence poll happens to bracket the real
        // window within the fixed deadline, even though the window existed.
        //
        // This version reuses PauseBeforeReservationUpdateInterceptor (added for
        // the rowsAffected == 0 regression test above, unmodified here) to pause
        // the real handler immediately before its own reservation UPDATE - a point
        // strictly after its real MarkAttemptStartedAsync call has already
        // succeeded, since that is an earlier, sequential await in the same
        // straight-line method body. With the handler provably suspended there,
        // the test directly and synchronously awaits one real call to
        // SweepStaleAttemptsAsync - constructing the overlap unconditionally via
        // await ordering, rather than sampling for it.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var seedDb = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            seedDb, tid, suffix, reservedAt: DateTime.UtcNow);

        var gateInterceptor = new PauseBeforeReservationUpdateInterceptor();
        await using var db = new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>()
                .UseNpgsql(cs)
                .AddInterceptors(gateInterceptor)
                .Options,
            NewTenant(tid, suffix));
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);
        var tracker = new RefundReservationAttemptTracker(cs);
        var handler = new SettleRefund_Handler(db, tenant, user, mediator, tracker);

        gateInterceptor.Arm();
        var settlementTask = handler.Handle(
            new SettleRefund_Command { RefundReservationId = reservationId, RefundMode = PaymentMode.Cash },
            CancellationToken.None);

        try
        {
            // Bounded wait used only as a failure safeguard (so a future change to
            // the handler's command shape fails loudly instead of hanging), not as
            // the mechanism that creates the overlap - the overlap itself comes from
            // the test's own await ordering below, not from this timeout.
            var reachedInTime = await Task.WhenAny(gateInterceptor.ReachedGate, Task.Delay(TimeSpan.FromSeconds(5)))
                == gateInterceptor.ReachedGate;
            Assert.True(reachedInTime,
                "Interceptor never observed the handler's reservation UPDATE within 5 seconds - " +
                "the handler's command shape may have changed; this test would otherwise hang.");
            Assert.Equal(1, gateInterceptor.MatchedCount);

            // Confirm the attempt marker is actually persisted at this point - the
            // handler's own MarkAttemptStartedAsync call is strictly earlier in its
            // sequential code than the UPDATE we just paused it before, so this
            // should already be set; verified independently rather than assumed.
            await using (var checkConn = new NpgsqlConnection(cs))
            {
                await checkConn.OpenAsync();
                await using var checkCmd = checkConn.CreateCommand();
                checkCmd.CommandText =
                    "SELECT \"SettlementAttemptedAt\" FROM \"RefundReservations\" WHERE \"Id\" = @id";
                checkCmd.Parameters.AddWithValue("id", reservationId);
                var attemptedAt = await checkCmd.ExecuteScalarAsync();
                Assert.NotNull(attemptedAt);
            }

            // Trigger the real, unmocked sweep synchronously while the handler
            // remains paused mid-settlement - this IS the deterministic overlap,
            // not a detection of one. SweepStaleAttemptsAsync's UPDATE only ever
            // sets State = 'Unknown' on rows it actually matches and writes, so its
            // returned count is the number of rows genuinely transitioned to
            // Unknown by this call - not a count of rows merely scanned/examined.
            // This reservation's SettlementAttemptedAt is only moments old, far
            // inside the 60-second threshold, so the WHERE clause's own
            // "SettlementAttemptedAt < cutoff" term structurally excludes it
            // regardless of timing. With exactly one reservation seeded under this
            // fresh tenant, a returned count of 0 is direct, unambiguous proof that
            // this specific in-flight row was not transitioned while the real sweep
            // ran concurrently with the real, paused settlement.
            var sweptCount = await tracker.SweepStaleAttemptsAsync(
                tid, TimeSpan.FromSeconds(RefundReservationSweeper.StaleThresholdSeconds), CancellationToken.None);
            Assert.Equal(0, sweptCount);

            seedDb.ChangeTracker.Clear();
            var duringPause = await seedDb.RefundReservations.SingleAsync(r => r.Id == reservationId);
            Assert.Equal(RefundReservationState.Pending, duringPause.State);

            gateInterceptor.Release();
            var result = await settlementTask;

            Assert.True(result.IsSuccess, result.Error);

            seedDb.ChangeTracker.Clear();
            var after = await seedDb.RefundReservations
                .IgnoreQueryFilters()
                .SingleAsync(r => r.Id == reservationId);
            Assert.Equal(RefundReservationState.Settled, after.State);
        }
        finally
        {
            // Gate cleanup (same mandatory safeguard as the rowsAffected == 0 test
            // above): never leave the handler task blocked on the gate if anything
            // above throws. Release unconditionally, then observe the task so a
            // faulted/cancelled handler doesn't surface as an unobserved exception
            // or hang the run.
            gateInterceptor.Release();
            try
            {
                await settlementTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch
            {
                // Already reporting the primary failure (if any) via the assertion
                // above; swallow here so cleanup itself never masks it or throws a
                // second, unrelated error out of the finally block.
            }
        }
    }

    // Test-only synchronization: both handlers must finish their initial Pending-state
    // read before either is allowed to begin the independent attempt-marker update.
    private sealed class TwoPartyBarrierAttemptTracker : IRefundReservationAttemptTracker
    {
        private readonly IRefundReservationAttemptTracker _inner;
        private readonly TaskCompletionSource<bool> _bothHandlersReached =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public TwoPartyBarrierAttemptTracker(IRefundReservationAttemptTracker inner)
        {
            _inner = inner;
        }

        public async Task<bool> MarkAttemptStartedAsync(
            Guid reservationId, DateTime attemptedAt, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _arrived) == 2)
                _bothHandlersReached.TrySetResult(true);

            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            var completedTask = await Task.WhenAny(_bothHandlersReached.Task, timeoutTask);

            if (completedTask != _bothHandlersReached.Task)
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException(
                    $"Only {Volatile.Read(ref _arrived)} of 2 handlers reached the settlement barrier within 10 seconds.");
            }

            return await _inner.MarkAttemptStartedAsync(reservationId, attemptedAt, cancellationToken);
        }

        public Task ClearAttemptAsync(Guid reservationId, DateTime attemptedAt, CancellationToken cancellationToken = default)
            => _inner.ClearAttemptAsync(reservationId, attemptedAt, cancellationToken);

        public Task<int> SweepStaleAttemptsAsync(
            Guid tenantId, TimeSpan staleThreshold, CancellationToken cancellationToken = default)
            => _inner.SweepStaleAttemptsAsync(tenantId, staleThreshold, cancellationToken);
    }

    // ------------------------------------------------------------------
    // 5. MediatR + FluentValidation pipeline tests (Phase 1 Item D)
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task Pipeline_ResolveUnknown_RejectsEmptyRefundReservationId()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = Guid.Empty,
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Customer confirmed payment",
            RefundMode = PaymentMode.Cash
        };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => mediator.Send(cmd));
        Assert.True(ex.Errors.ContainsKey(nameof(ResolveUnknownRefund_Command.RefundReservationId)));
    }

    [Theory]
    [InlineData(RefundReservationState.Pending)]
    [InlineData(RefundReservationState.Unknown)]
    [InlineData(RefundReservationState.Cancelled)]
    public async Task Pipeline_ResolveUnknown_RejectsInvalidTargetState(RefundReservationState invalidTarget)
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = Guid.NewGuid(),
            TargetState = invalidTarget,
            ResolutionReason = "Invalid target state attempt",
            RefundMode = PaymentMode.Cash
        };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => mediator.Send(cmd));
        Assert.True(ex.Errors.ContainsKey(nameof(ResolveUnknownRefund_Command.TargetState)));
        Assert.Contains("TargetState must be Settled or Failed.", ex.Errors[nameof(ResolveUnknownRefund_Command.TargetState)][0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Pipeline_ResolveUnknown_RejectsEmptyResolutionReason(string? emptyReason)
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = Guid.NewGuid(),
            TargetState = RefundReservationState.Failed,
            ResolutionReason = emptyReason!
        };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => mediator.Send(cmd));
        Assert.True(ex.Errors.ContainsKey(nameof(ResolveUnknownRefund_Command.ResolutionReason)));
    }

    [PostgreSqlC1Fact]
    public async Task Pipeline_ResolveUnknown_RejectsResolutionReason_Exceeding500Chars()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = Guid.NewGuid(),
            TargetState = RefundReservationState.Failed,
            ResolutionReason = new string('x', 501)
        };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => mediator.Send(cmd));
        Assert.True(ex.Errors.ContainsKey(nameof(ResolveUnknownRefund_Command.ResolutionReason)));
    }

    [PostgreSqlC1Fact]
    public async Task Pipeline_ResolveUnknown_RejectsSettledWithoutRefundMode()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = Guid.NewGuid(),
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Settled without specifying mode",
            RefundMode = null
        };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => mediator.Send(cmd));
        Assert.True(ex.Errors.ContainsKey(nameof(ResolveUnknownRefund_Command.RefundMode)));
        Assert.Contains("RefundMode is required when resolving to Settled.", ex.Errors[nameof(ResolveUnknownRefund_Command.RefundMode)][0]);
    }

    [PostgreSqlC1Fact]
    public async Task Pipeline_ResolveUnknown_RejectsUnsupportedRefundMode()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = Guid.NewGuid(),
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Settled with exchange credit",
            RefundMode = PaymentMode.ExchangeCredit
        };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => mediator.Send(cmd));
        Assert.True(ex.Errors.ContainsKey(nameof(ResolveUnknownRefund_Command.RefundMode)));
        Assert.Contains("Refund mode must be Cash, UPI, or StoreCredit.", ex.Errors[nameof(ResolveUnknownRefund_Command.RefundMode)][0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Pipeline_ResolveUnknown_RejectsUpiWithoutReferenceNumber(string? missingRef)
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = Guid.NewGuid(),
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Paid via UPI",
            RefundMode = PaymentMode.UPI,
            ReferenceNumber = missingRef
        };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => mediator.Send(cmd));
        Assert.True(ex.Errors.ContainsKey(nameof(ResolveUnknownRefund_Command.ReferenceNumber)));
        Assert.Contains("Reference number is required for UPI refunds.", ex.Errors[nameof(ResolveUnknownRefund_Command.ReferenceNumber)][0]);
    }

    [PostgreSqlC1Fact]
    public async Task Pipeline_ResolveUnknown_RejectsReferenceNumber_Exceeding200Chars()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = Guid.NewGuid(),
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Paid via UPI with long ref",
            RefundMode = PaymentMode.UPI,
            ReferenceNumber = new string('9', 201)
        };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => mediator.Send(cmd));
        Assert.True(ex.Errors.ContainsKey(nameof(ResolveUnknownRefund_Command.ReferenceNumber)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10.50)]
    public async Task Pipeline_ResolveUnknown_RejectsRefundAmount_ZeroOrNegative(decimal invalidAmount)
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = Guid.NewGuid(),
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Invalid amount specified",
            RefundMode = PaymentMode.Cash,
            RefundAmount = invalidAmount
        };

        var ex = await Assert.ThrowsAsync<ValidationException>(() => mediator.Send(cmd));
        Assert.True(ex.Errors.ContainsKey(nameof(ResolveUnknownRefund_Command.RefundAmount)));
    }

    [PostgreSqlC1Fact]
    public async Task StaleAttempt_SweptToUnknown_ThenManagerResolvesToSettled_RecordsOneRefund()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        var (reservationId, saleReturnId, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddMinutes(-2),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: DateTime.UtcNow.AddSeconds(-70));

        var tracker = new RefundReservationAttemptTracker(cs);

        var swept = await RefundReservationSweeper.SweepAsync(
            tracker, tid, CancellationToken.None);

        Assert.True(swept >= 1, "The stale settlement attempt should be swept.");

        db.ChangeTracker.Clear();

        var afterSweep = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);

        Assert.Equal(RefundReservationState.Unknown, afterSweep.State);
        Assert.Null(afterSweep.ResolvedAt);

        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var audit = new TestAuditLogService();
        var mediator = BuildPipelineMediator(db, tenant, user, audit);

        var result = await mediator.Send(new ResolveUnknownRefund_Command
        {
            RefundReservationId = reservationId,
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Manager verified cash refund evidence",
            RefundMode = PaymentMode.Cash
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data!.RefundTransactionId);
        Assert.Equal(RefundReservationState.Settled, result.Data.ResolvedState);

        db.ChangeTracker.Clear();

        var afterResolution = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);

        Assert.Equal(RefundReservationState.Settled, afterResolution.State);
        Assert.Equal("Manager verified cash refund evidence", afterResolution.ResolutionReason);

        var refundCount = await db.RefundTransactions
            .IgnoreQueryFilters()
            .CountAsync(t => t.SaleReturnId == saleReturnId);

        Assert.Equal(1, refundCount);

        // C4 P0-C: resolution must stage exactly one audit entry.
        var entry = Assert.Single(audit.Calls.Where(a =>
            a.EntityId == reservationId &&
            a.Action == AuditAction.RefundReservationResolved));
        Assert.Equal("RefundReservation", entry.EntityType);
        Assert.Contains("resolved to Settled", entry.Description);
        Assert.Contains("Manager verified cash refund evidence", entry.Description);
        Assert.Contains(result.Data.RefundTransactionId!.Value.ToString(), entry.Description);
    }

    [PostgreSqlC1Fact]
    public async Task StaleAttempt_SweptToUnknown_ThenManagerResolvesToFailed_NoRefund_AuditRecorded_TerminalState()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        var (reservationId, saleReturnId, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddMinutes(-2),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: DateTime.UtcNow.AddSeconds(-70));

        var tracker = new RefundReservationAttemptTracker(cs);
        var swept = await RefundReservationSweeper.SweepAsync(tracker, tid, CancellationToken.None);
        Assert.True(swept >= 1, "The stale settlement attempt should be swept.");

        db.ChangeTracker.Clear();
        var unknown = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Unknown, unknown.State);

        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var audit = new TestAuditLogService();
        var mediator = BuildPipelineMediator(db, tenant, user, audit);

        const string reason = "Manager verified gateway: refund never reached customer";

        // 1. Resolve Unknown -> Failed.
        var result = await mediator.Send(new ResolveUnknownRefund_Command
        {
            RefundReservationId = reservationId,
            TargetState = RefundReservationState.Failed,
            ResolutionReason = reason
        });

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(RefundReservationState.Failed, result.Data!.ResolvedState);
        Assert.Null(result.Data.RefundTransactionId);

        // 2. Reservation state and resolution fields persisted.
        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Failed, after.State);
        Assert.NotNull(after.ResolvedAt);
        Assert.Equal(user.UserId, after.ResolvedByUserId);
        Assert.Equal(reason, after.ResolutionReason);

        // 3. No refund transaction created.
        Assert.Equal(0, await db.RefundTransactions
            .IgnoreQueryFilters()
            .CountAsync(t => t.SaleReturnId == saleReturnId));

        // 4. Exactly one audit entry describing the Failed outcome.
        var entry = Assert.Single(audit.Calls.Where(a =>
            a.EntityId == reservationId &&
            a.Action == AuditAction.RefundReservationResolved));
        Assert.Equal("RefundReservation", entry.EntityType);
        Assert.Contains("resolved to Failed", entry.Description);
        Assert.Contains(reason, entry.Description);

        // 5. Failed is terminal: a later Settled attempt is refused and
        //    creates no refund and no extra audit entry.
        var retry = await mediator.Send(new ResolveUnknownRefund_Command
        {
            RefundReservationId = reservationId,
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Attempt to overwrite a Failed resolution",
            RefundMode = PaymentMode.Cash
        });
        Assert.False(retry.IsSuccess);

        db.ChangeTracker.Clear();
        var final = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Failed, final.State);
        Assert.Equal(0, await db.RefundTransactions
            .IgnoreQueryFilters()
            .CountAsync(t => t.SaleReturnId == saleReturnId));
        Assert.Equal(1, audit.Calls.Count(a =>
            a.EntityId == reservationId &&
            a.Action == AuditAction.RefundReservationResolved));
    }
    [PostgreSqlC1Fact]
    public async Task Pipeline_ResolveUnknown_RetryAfterSettled_DoesNotCreateDuplicateRefund()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var (reservationId, saleReturnId, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-120),
            state: RefundReservationState.Unknown);

        var command = new ResolveUnknownRefund_Command
        {
            RefundReservationId = reservationId,
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Manager verified cash refund evidence",
            RefundMode = PaymentMode.Cash
        };

        var firstResult = await mediator.Send(command);

        Assert.True(firstResult.IsSuccess, firstResult.Error);
        Assert.NotNull(firstResult.Data!.RefundTransactionId);

        db.ChangeTracker.Clear();

        var firstRefundCount = await db.RefundTransactions
            .IgnoreQueryFilters()
            .CountAsync(t => t.SaleReturnId == saleReturnId);

        Assert.Equal(1, firstRefundCount);

        var retryResult = await mediator.Send(command);

        Assert.False(retryResult.IsSuccess);

        db.ChangeTracker.Clear();

        var reservation = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);

        var finalRefundCount = await db.RefundTransactions
            .IgnoreQueryFilters()
            .CountAsync(t => t.SaleReturnId == saleReturnId);

        Assert.Equal(RefundReservationState.Settled, reservation.State);
        Assert.Equal(1, finalRefundCount);
    }
    [PostgreSqlC1Fact]
    public async Task Pipeline_ResolveUnknown_ValidCommand_PassesPipelineAndExecutesHandler()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildPipelineMediator(db, tenant, user);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-120),
            state: RefundReservationState.Unknown);

        var cmd = new ResolveUnknownRefund_Command
        {
            RefundReservationId = reservationId,
            TargetState = RefundReservationState.Settled,
            ResolutionReason = "Customer verified cash payout at till",
            RefundMode = PaymentMode.Cash
        };

        var result = await mediator.Send(cmd);
        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data!.RefundTransactionId);
        Assert.Equal(RefundReservationState.Settled, result.Data.ResolvedState);

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Settled, after.State);
        Assert.Equal("Customer verified cash payout at till", after.ResolutionReason);
    }
}
