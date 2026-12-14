// C4 Phase B - RefundReservationSweeper and SettleRefund_Handler tests.
// Test 4 - sweep transitions stale Pending reservations to Unknown (ResolvedAt stays NULL).
// Test 5 - sweep does NOT transition reservations younger than 60s.
// Test 9 - SaleReturn.Status aggregating: Pending until all reservations terminal, then Completed.

using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using MediatR;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace BoutiquePOS.Tests;

public class SettleRefund_CostLayerTests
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
        t.SetTenant(tid, "c4-settle-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
        => new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));

    // Test double for IAuditLogService (P0-C audit correction): captures every
    // LogInTransaction call so a test can assert exactly what was staged, without
    // needing a real IHttpContextAccessor/BoutiqueDbContext-backed AuditLogService.
    // LogAsync is not used by ResolveUnknownRefund_Handler but is implemented to
    // satisfy the interface.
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

    // Minimal IHttpContextAccessor for the real-AuditLogService integration test
    // below - no HTTP request exists in a unit test, so HttpContext is just null.
    private sealed class NullHttpContextAccessor : Microsoft.AspNetCore.Http.IHttpContextAccessor
    {
        public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get => null; set { } }
    }

    // Seeds Category, Product, ProductVariant, InventoryStock, Sale, SaleItem,
    // SaleReturn, SaleReturnItem, and one RefundReservation with the given
    // ReservedAt and State. Returns the reservation id.
    private static async Task<(Guid ReservationId, Guid SaleReturnId, Guid SaleReturnItemId)>
        SeedReservation(
            BoutiqueDbContext db, Guid tid, string suffix,
            DateTime reservedAt,
            RefundReservationState state = RefundReservationState.Pending,
            DateTime? settlementAttemptedAt = null)
    {
        var category = new Domain.Entities.Catalog.Category { TenantId = tid, Name = "C4SettleCat-" + suffix };
        var product = new Domain.Entities.Catalog.Product
        {
            TenantId = tid, Name = "C4SettleProd-" + suffix,
            ProductCode = "C4SETTLE-" + suffix, CategoryId = category.Id, GstRate = 18m, IsActive = true
        };
        var variant = new Domain.Entities.Catalog.ProductVariant
        {
            TenantId = tid, ProductId = product.Id,
            Sku = "C4SETTLE-SKU-" + suffix, SellingPrice = 100m, IsActive = true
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
            ReturnReason = "C4 settle test " + suffix,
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

    // C4 P0-C correction (23 Nov 2026 review): "Unknown" now means a settlement
    // was actually attempted and its outcome is uncertain, not merely that the
    // return has sat idle. The tests below replace the pre-correction
    // ReservedAt-only sweep tests and pin down the new, attempt-stamp-driven
    // semantics directly against the reviewer's ask.

    [PostgreSqlC1Fact]
    public async Task Sweep_DoesNotTransition_OldIdlePending_WithNoAttemptStamp()
    {
        // An ordinary return nobody has gotten to yet, however old, is not
        // "Unknown" - nothing uncertain has happened to it. This is the
        // exact case the reviewer flagged: a merely-idle Pending reservation
        // must stay Pending indefinitely.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddHours(-6),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: null);

        await RefundReservationSweeper.SweepAsync(new RefundReservationAttemptTracker(cs), tid, CancellationToken.None);

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Pending, after.State);
        Assert.Null(after.ResolvedAt);
    }

    [PostgreSqlC1Fact]
    public async Task Sweep_TransitionsStaleAttempt_ToUnknown_WithoutResolvedAt()
    {
        // ReservedAt is recent (well under the threshold) - only the stale
        // SettlementAttemptedAt should trigger the sweep, proving it is the
        // attempt timestamp (not ReservedAt) that now governs.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-5),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: DateTime.UtcNow.AddSeconds(-70));

        var rowsAffected = await RefundReservationSweeper.SweepAsync(new RefundReservationAttemptTracker(cs), tid, CancellationToken.None);
        Assert.True(rowsAffected >= 1, "Sweep should have transitioned at least one row.");

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Unknown, after.State);
        Assert.Null(after.ResolvedAt);
        Assert.Null(after.ResolvedByUserId);
    }

    [PostgreSqlC1Fact]
    public async Task Sweep_DoesNotTransition_RecentAttempt()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-50),
            state: RefundReservationState.Pending,
            settlementAttemptedAt: DateTime.UtcNow.AddSeconds(-10));

        await RefundReservationSweeper.SweepAsync(new RefundReservationAttemptTracker(cs), tid, CancellationToken.None);

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Pending, after.State);
        Assert.Null(after.ResolvedAt);
    }

    [PostgreSqlC1Fact]
    public async Task AttemptTracker_MarkAndClear_PersistIndependently_OfCallersTransaction()
    {
        // Proves the core correctness property IRefundReservationAttemptTracker
        // exists for: its writes must survive even if the caller's own
        // transaction later rolls back (simulating a process crash between the
        // independent commit and the caller's own commit).
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow,
            state: RefundReservationState.Pending);

        var tracker = new RefundReservationAttemptTracker(cs);
        var stamp = DateTime.UtcNow;

        // Open an unrelated transaction on a second context to stand in for
        // "whatever ambient transaction a caller happens to have open", then
        // mark the attempt (independent connection) and roll the ambient one
        // back - exactly the crash scenario.
        await using var ambientDb = NewDb(cs, tid, suffix);
        await using var ambientTx = await ambientDb.Database.BeginTransactionAsync();
        Assert.True(await tracker.MarkAttemptStartedAsync(reservationId, stamp, CancellationToken.None));
        await ambientTx.RollbackAsync();

        await using var freshDb = NewDb(cs, tid, suffix);
        var afterMark = await freshDb.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.NotNull(afterMark.SettlementAttemptedAt);
        Assert.Equal(stamp, afterMark.SettlementAttemptedAt!.Value, TimeSpan.FromSeconds(1));

        // ClearAttemptAsync is equally independent.
        await tracker.ClearAttemptAsync(reservationId, stamp, CancellationToken.None);
        await using var freshDb2 = NewDb(cs, tid, suffix);
        var afterClear = await freshDb2.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Null(afterClear.SettlementAttemptedAt);
    }

    [PostgreSqlC1Fact]
    public async Task AttemptTracker_OnlyActiveOwnerCanClearMarker()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow,
            state: RefundReservationState.Pending);

        var tracker = new RefundReservationAttemptTracker(cs);
        var firstAttempt = DateTime.UtcNow.AddMinutes(-2);
        var secondAttempt = DateTime.UtcNow;

        Assert.True(await tracker.MarkAttemptStartedAsync(
            reservationId, firstAttempt, CancellationToken.None));

        Assert.False(await tracker.MarkAttemptStartedAsync(
            reservationId, secondAttempt, CancellationToken.None));

        await tracker.ClearAttemptAsync(reservationId, firstAttempt, CancellationToken.None);
        Assert.True(await tracker.MarkAttemptStartedAsync(
            reservationId, secondAttempt, CancellationToken.None));

        // A delayed clear from the first owner must not clear the newer marker.
        await tracker.ClearAttemptAsync(reservationId, firstAttempt, CancellationToken.None);

        await using var verifyDb = NewDb(cs, tid, suffix);
        var persisted = await verifyDb.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);

        Assert.Equal(secondAttempt, persisted.SettlementAttemptedAt!.Value, TimeSpan.FromMilliseconds(1));
    }
    [PostgreSqlC1Fact]
    public async Task SettleRefund_Success_ClearsAttemptStamp()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow,
            state: RefundReservationState.Pending);

        var handler = new BoutiquePOS.Application.Features.Returns.SettleRefund.SettleRefund_Handler(
            db, tenant, user, mediator, new RefundReservationAttemptTracker(cs));

        var result = await handler.Handle(
            new BoutiquePOS.Application.Features.Returns.SettleRefund.SettleRefund_Command
            {
                RefundReservationId = reservationId,
                RefundMode = PaymentMode.Cash
            },
            CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Settled, after.State);
        Assert.Null(after.SettlementAttemptedAt);
    }

    // Seeds a SaleReturn with TWO SaleReturnItems, each with a Pending RefundReservation.
    private static async Task<(Guid SaleReturnId, Guid Reservation1Id, Guid Reservation2Id)>
        SeedTwoLineReturn(BoutiqueDbContext db, Guid tid, string suffix)
    {
        var category = new Domain.Entities.Catalog.Category { TenantId = tid, Name = "C4AggCat-" + suffix };
        var product = new Domain.Entities.Catalog.Product
        {
            TenantId = tid, Name = "C4AggProd-" + suffix,
            ProductCode = "C4AGG-" + suffix, CategoryId = category.Id, GstRate = 18m, IsActive = true
        };
        var variant = new Domain.Entities.Catalog.ProductVariant
        {
            TenantId = tid, ProductId = product.Id,
            Sku = "C4AGG-SKU-" + suffix, SellingPrice = 100m, IsActive = true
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
            ReturnReason = "C4 aggregate test " + suffix,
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

    // Minimal MediatR setup so SettleRefund_Handler can dispatch RecordRefund_Handler.
    private static IMediator BuildMediator(BoutiqueDbContext db, TenantContext tenant, ICurrentUserContext user)
    {
        TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId).GetAwaiter().GetResult(); // C4 P0-6
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(tenant);
        services.AddSingleton<ICurrentUserContext>(user);
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<BoutiquePOS.Application.Features.Returns.SettleRefund.SettleRefund_Handler>());
        services.AddScoped<IStoreCreditService, StoreCreditService>();
        services.AddScoped<IRefundReservationAttemptTracker>(_ => new RefundReservationAttemptTracker(db.Database.GetConnectionString()!));
        var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        return Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IMediator>(provider);
    }

    [PostgreSqlC1Fact]
    public async Task SettleBothReservations_TransitionsStatus_PendingThenCompleted()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();

        var (saleReturnId, res1Id, res2Id) = await SeedTwoLineReturn(db, tid, suffix);

        var mediator = BuildMediator(db, tenant, user);
        var settleHandler = new BoutiquePOS.Application.Features.Returns.SettleRefund.SettleRefund_Handler(db, tenant, user, mediator, new RefundReservationAttemptTracker(cs));

        // Settle first reservation -> status should remain Pending.
        var r1 = await settleHandler.Handle(
            new BoutiquePOS.Application.Features.Returns.SettleRefund.SettleRefund_Command
            {
                RefundReservationId = res1Id,
                RefundMode = PaymentMode.Cash
            }, CancellationToken.None);
        Assert.True(r1.IsSuccess, r1.Error);

        db.ChangeTracker.Clear();
        var statusAfterFirst = await db.SaleReturns
            .IgnoreQueryFilters()
            .Where(r => r.Id == saleReturnId)
            .Select(r => r.Status)
            .SingleAsync();
        Assert.Equal(ReturnStatus.Pending, statusAfterFirst);

        // Settle second reservation -> status becomes Completed.
        var r2 = await settleHandler.Handle(
            new BoutiquePOS.Application.Features.Returns.SettleRefund.SettleRefund_Command
            {
                RefundReservationId = res2Id,
                RefundMode = PaymentMode.Cash
            }, CancellationToken.None);
        Assert.True(r2.IsSuccess, r2.Error);

        db.ChangeTracker.Clear();
        var statusAfterSecond = await db.SaleReturns
            .IgnoreQueryFilters()
            .Where(r => r.Id == saleReturnId)
            .Select(r => r.Status)
            .SingleAsync();
        Assert.Equal(ReturnStatus.Completed, statusAfterSecond);
    }

    private sealed class TestUserContext : BoutiquePOS.Domain.Interfaces.ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    [PostgreSqlC1Fact]
    public async Task SettleRefund_UnknownReservation_RequiresManagerResolution_AndRecordsNoRefund()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-120),
            state: RefundReservationState.Unknown);

        var handler = new BoutiquePOS.Application.Features.Returns.SettleRefund.SettleRefund_Handler(
            db, tenant, user, mediator, new RefundReservationAttemptTracker(cs));

        var result = await handler.Handle(
            new BoutiquePOS.Application.Features.Returns.SettleRefund.SettleRefund_Command
            {
                RefundReservationId = reservationId,
                RefundMode = PaymentMode.Cash
            },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Unknown reservations must be resolved by a manager", result.Error ?? "");

        db.ChangeTracker.Clear();

        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);

        Assert.Equal(RefundReservationState.Unknown, after.State);
        Assert.Null(after.ResolvedAt);
        Assert.Null(after.ResolvedByUserId);

        var refundCount = await db.RefundTransactions
            .IgnoreQueryFilters()
            .CountAsync(t => t.RefundReservationId == reservationId);

        Assert.Equal(0, refundCount);
    }
    [PostgreSqlC1Fact]
    public async Task ResolveUnknown_ToSettled_RecordsRefundTransaction()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (reservationId, saleReturnId, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-120),
            state: RefundReservationState.Unknown);

        var auditLog = new TestAuditLogService();
        var handler = new BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund.ResolveUnknownRefund_Handler(db, tenant, user, mediator, new RefundReservationAttemptTracker(cs), auditLog);
        var result = await handler.Handle(
            new BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund.ResolveUnknownRefund_Command
            {
                RefundReservationId = reservationId,
                TargetState = RefundReservationState.Settled,
                ResolutionReason = "Verified with customer - paid via cash",
                RefundMode = PaymentMode.Cash
            }, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data!.RefundTransactionId);

        // P0-C audit correction: exactly one audit entry for the Settled resolution.
        var settledAuditCall = Assert.Single(auditLog.Calls);
        Assert.Equal(AuditAction.RefundReservationResolved, settledAuditCall.Action);
        Assert.Equal(reservationId, settledAuditCall.EntityId);
        Assert.Contains("Settled", settledAuditCall.Description);

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Settled, after.State);
        Assert.NotNull(after.ResolvedAt);
        Assert.Equal(user.UserId, after.ResolvedByUserId);
        Assert.Equal("Verified with customer - paid via cash", after.ResolutionReason);

        var refundTx = await db.RefundTransactions
            .IgnoreQueryFilters()
            .SingleAsync(t => t.RefundReservationId == reservationId);
        Assert.Equal(saleReturnId, refundTx.SaleReturnId);
    }

    [PostgreSqlC1Fact]
    public async Task ResolveUnknown_ToFailed_NoRefundRecorded_AndNewReservationAllowed()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (reservationId, saleReturnId, saleReturnItemId) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-120),
            state: RefundReservationState.Unknown);

        var auditLog = new TestAuditLogService();
        var handler = new BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund.ResolveUnknownRefund_Handler(db, tenant, user, mediator, new RefundReservationAttemptTracker(cs), auditLog);
        var result = await handler.Handle(
            new BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund.ResolveUnknownRefund_Command
            {
                RefundReservationId = reservationId,
                TargetState = RefundReservationState.Failed,
                ResolutionReason = "Customer never received refund - cancelled"
            }, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Null(result.Data!.RefundTransactionId);

        // P0-C audit correction: exactly one audit entry for the Failed resolution.
        var failedAuditCall = Assert.Single(auditLog.Calls);
        Assert.Equal(AuditAction.RefundReservationResolved, failedAuditCall.Action);
        Assert.Equal(reservationId, failedAuditCall.EntityId);
        Assert.Contains("Failed", failedAuditCall.Description);

        db.ChangeTracker.Clear();
        var after = await db.RefundReservations
            .IgnoreQueryFilters()
            .SingleAsync(r => r.Id == reservationId);
        Assert.Equal(RefundReservationState.Failed, after.State);

        var refundCount = await db.RefundTransactions
            .IgnoreQueryFilters()
            .CountAsync(t => t.RefundReservationId == reservationId);
        Assert.Equal(0, refundCount);

        // The partial unique index only blocks Pending/Unknown, so a new
        // reservation for the same SaleReturnItemId can now be created.
        db.RefundReservations.Add(new BoutiquePOS.Domain.Entities.Returns.RefundReservation
        {
            TenantId = tid,
            SaleReturnItemId = saleReturnItemId,
            ReservedQuantity = 2m,
            ReservedAmount = 200m,
            State = RefundReservationState.Pending,
            ReservedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    [PostgreSqlC1Fact]
    public async Task ResolveUnknown_RejectsNonUnknownState()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-5),
            state: RefundReservationState.Pending);

        var auditLog = new TestAuditLogService();
        var handler = new BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund.ResolveUnknownRefund_Handler(db, tenant, user, mediator, new RefundReservationAttemptTracker(cs), auditLog);
        var result = await handler.Handle(
            new BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund.ResolveUnknownRefund_Command
            {
                RefundReservationId = reservationId,
                TargetState = RefundReservationState.Settled,
                ResolutionReason = "Should be rejected",
                RefundMode = PaymentMode.Cash
            }, CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Contains("Only Unknown reservations can be resolved", result.Error ?? "");

        // P0-C audit correction: a rejected (non-Unknown) resolution attempt must
        // leave no audit trace - the handler returns before reaching the audit call.
        Assert.Empty(auditLog.Calls);
    }

    [PostgreSqlC1Fact]
    public async Task ResolveUnknown_ToSettled_PersistsAuditLogRowInPostgres()
    {
        // P0-C audit correction: the TestAuditLogService double used above proves
        // the handler CALLS LogInTransaction with the right shape, but a double
        // never touches Postgres - it cannot prove a row actually lands in the
        // AuditLogs table. This test wires the REAL AuditLogService instead (same
        // DbContext as the handler, so its SaveChangesAsync call commits this row
        // together with the reservation/refund changes) and reads the row back.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        var tenant = NewTenant(tid, suffix);
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (reservationId, _, _) = await SeedReservation(
            db, tid, suffix,
            reservedAt: DateTime.UtcNow.AddSeconds(-120),
            state: RefundReservationState.Unknown);

        // Minimal IHttpContextAccessor stub - no real HTTP request exists in a
        // unit test, and AuditLogService already handles a null HttpContext via a
        // null-conditional access when building the IpAddress field.
        var realAuditLog = new AuditLogService(db, tenant, user, new NullHttpContextAccessor());
        var handler = new BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund.ResolveUnknownRefund_Handler(
            db, tenant, user, mediator, new RefundReservationAttemptTracker(cs), realAuditLog);

        var result = await handler.Handle(
            new BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund.ResolveUnknownRefund_Command
            {
                RefundReservationId = reservationId,
                TargetState = RefundReservationState.Settled,
                ResolutionReason = "Verified with customer - paid via cash",
                RefundMode = PaymentMode.Cash
            }, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);

        db.ChangeTracker.Clear();
        var auditRow = await db.AuditLogs
            .IgnoreQueryFilters()
            .SingleAsync(a => a.TenantId == tid
                            && a.Action == AuditAction.RefundReservationResolved
                            && a.EntityId == reservationId);
        Assert.Equal("RefundReservation", auditRow.EntityType);
        Assert.Equal(user.UserId, auditRow.UserId);
        Assert.Contains("Settled", auditRow.Description);
        Assert.Contains("Verified with customer - paid via cash", auditRow.Description);
    }
}
