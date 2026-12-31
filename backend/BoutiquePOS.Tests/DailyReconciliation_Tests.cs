using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Approvals.RequestShiftReopenToken;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Application.Features.Shifts.RecordCashMovement;
using BoutiquePOS.Application.Features.Shifts.Reopen;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class DailyReconciliation_Tests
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

    private static async Task<Guid> SeedCashier(BoutiqueDbContext db, Guid tenantId)
    {
        var user = new User
        {
            TenantId = tenantId,
            Email = $"cashier-{Guid.NewGuid():N}@example.com",
            PasswordHash = "x",
            FullName = "Cashier User",
            Role = UserRole.Cashier,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private static async Task<Shift> SeedOpenShift(
        BoutiqueDbContext db, Guid tenantId, Guid storeId, Guid cashierId, decimal openingFloat = 500m)
    {
        var shift = new Shift
        {
            TenantId = tenantId,
            StoreId = storeId,
            CashierUserId = cashierId,
            OpenedByUserId = cashierId,
            OpenedAt = DateTime.UtcNow,
            BusinessDate = TestBusinessDay.Today(),
            OpeningFloat = openingFloat,
            Status = ShiftStatus.Open,
            CreatedAt = DateTime.UtcNow,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift;
    }

    private static async Task<Shift> SeedOpenShift(
        BoutiqueDbContext db, Guid tenantId, Guid storeId, Guid cashierId,
        decimal openingFloat, DateTime openedAtUtc, DateOnly businessDate)
    {
        var shift = new Shift
        {
            TenantId = tenantId,
            StoreId = storeId,
            CashierUserId = cashierId,
            OpenedByUserId = cashierId,
            OpenedAt = openedAtUtc,
            BusinessDate = businessDate,
            OpeningFloat = openingFloat,
            Status = ShiftStatus.Open,
            CreatedAt = openedAtUtc,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift;
    }

    [Fact]
    public async Task EmptyDay_ReturnsExpectedCashFromFloatOnly()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        await SeedOpenShift(db, tenantId, storeId, cashierId, 500m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);
        var today = TestBusinessDay.Today();

        var report = await service.GetDailyReconciliationAsync(today, storeId, CancellationToken.None);

        Assert.Equal(today, report.BusinessDate);
        Assert.Equal(storeId, report.StoreId);
        // 20 original lines + ReturnsTax, ReturnsGross, NetRevenue, NetTax, NetTrade (C4 P0-1).
        Assert.Equal(27, report.Lines.Count);
        Assert.Equal(500m, report.OpeningFloat);
        Assert.Equal(0m, report.CashSales);
        Assert.Equal(0m, report.RefundCash);
        Assert.Equal(500m, report.ExpectedCash);
        Assert.Equal(0m, report.CountedCash);
        Assert.Equal(-500m, report.Variance);
    }

    [Fact]
    public async Task FullDay_Aggregates20LinesCorrectly()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m);

        var today = TestBusinessDay.Today();
        var tenant = new TestTenantContext { TenantId = tenantId };
        var cashierContext = new TestUserContext { UserId = cashierId };

        // 1. CashMovements
        var moveHandler = new RecordCashMovement_Handler(db, tenant, cashierContext, new TestAuditLog());
        await moveHandler.Handle(new RecordCashMovement_Command
        {
            ShiftId = shift.Id,
            Type = CashMovementType.PaidIn,
            Reason = CashMovementReason.FloatAdjustment,
            Amount = 100m,
        }, CancellationToken.None);

        await moveHandler.Handle(new RecordCashMovement_Command
        {
            ShiftId = shift.Id,
            Type = CashMovementType.PaidOut,
            Reason = CashMovementReason.PettyExpense,
            Amount = 40m,
        }, CancellationToken.None);

        // 2. Customer Collection Cash & NonCash
        var cust = new Customer
        {
            TenantId = tenantId,
            Name = "Credit Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N").Substring(0, 9),
            IsActive = true,
        };
        db.Customers.Add(cust);
        await db.SaveChangesAsync();

        db.CustomerCollections.Add(new CustomerCollection
        {
            TenantId = tenantId,
            CustomerId = cust.Id,
            CollectedByUserId = cashierId,
            Amount = 30m,
            PaymentMode = PaymentMode.Cash,
            CollectedAt = DateTime.UtcNow,
            IdempotencyKey = Guid.NewGuid(),
        });

        db.CustomerCollections.Add(new CustomerCollection
        {
            TenantId = tenantId,
            CustomerId = cust.Id,
            CollectedByUserId = cashierId,
            Amount = 50m,
            PaymentMode = PaymentMode.UPI,
            CollectedAt = DateTime.UtcNow,
            IdempotencyKey = Guid.NewGuid(),
        });

        // 3. CustomerLedger (Credit Sales Today)
        db.CustomerLedgers.Add(new CustomerLedger
        {
            TenantId = tenantId,
            CustomerId = cust.Id,
            State = CustomerLedgerState.Posted,
            ReferenceType = "Sale",
            ReferenceId = Guid.NewGuid(),
            AmountDelta = 200m,
            BalanceAfter = 200m,
            PostedAt = DateTime.UtcNow,
        });

        // 4. StoreCreditLedger (Redemption Today)
        db.StoreCreditLedgers.Add(new StoreCreditLedger
        {
            TenantId = tenantId,
            CustomerId = cust.Id,
            ReferenceType = "Redemption",
            ReferenceId = Guid.NewGuid(),
            AmountDelta = -75m,
            BalanceAfter = 0m,
            PostedAt = DateTime.UtcNow,
            CreatedByUserId = cashierId,
        });

        await db.SaveChangesAsync();

        // Close shift with counted cash matching expected (500 + 100 - 40 + 30 = 590)
        var service = new DailyReconciliationService(db, tenant);
        var closeHandler = new CloseShift_Handler(
            db, tenant, cashierContext, new TestAuditLog(), service);

        var closeRes = await closeHandler.Handle(new CloseShift_Command
        {
            ShiftId = shift.Id,
            CountedCash = 590m,
        }, CancellationToken.None);
        Assert.True(closeRes.IsSuccess);

        // Generate Daily Reconciliation Report
        var report = await service.GetDailyReconciliationAsync(today, storeId, CancellationToken.None);

        Assert.Equal(500m, report.OpeningFloat);
        Assert.Equal(100m, report.PaidIn);
        Assert.Equal(40m, report.PaidOut);
        Assert.Equal(30m, report.CollectionCash);
        Assert.Equal(50m, report.CollectionNonCash);
        Assert.Equal(590m, report.ExpectedCash);
        Assert.Equal(590m, report.CountedCash);
        Assert.Equal(0m, report.Variance);
        Assert.Equal(200m, report.CreditSalesToday);
        Assert.Equal(75m, report.StoreCreditRedeemedToday);
        Assert.Equal(80m, report.CollectionsOfOldDues); // 30 cash + 50 upi
    }

    [Fact]
    public async Task ReversedCollection_ExcludedFromCollectionCash_IncludedInReversalsToday()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        await SeedOpenShift(db, tenantId, storeId, cashierId, 500m);

        var cust = new Customer
        {
            TenantId = tenantId,
            Name = "Reversed Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N").Substring(0, 9),
            IsActive = true,
        };
        db.Customers.Add(cust);
        await db.SaveChangesAsync();

        db.CustomerCollections.Add(new CustomerCollection
        {
            TenantId = tenantId,
            CustomerId = cust.Id,
            CollectedByUserId = cashierId,
            Amount = 150m,
            PaymentMode = PaymentMode.Cash,
            CollectedAt = DateTime.UtcNow,
            ReversedAt = DateTime.UtcNow,
            IdempotencyKey = Guid.NewGuid(),
        });

        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);
        var today = TestBusinessDay.Today();

        var report = await service.GetDailyReconciliationAsync(today, storeId, CancellationToken.None);

        Assert.Equal(0m, report.CollectionCash);
        Assert.Equal(150m, report.ReversalsToday);
        Assert.Equal(500m, report.ExpectedCash);
    }

    [Fact]
    public async Task SupersededShiftClose_OnlyCountsLatestVersion()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var cashierContext = new TestUserContext { UserId = cashierId };
        var service = new DailyReconciliationService(db, tenant);

        // Close 1: Counted = 500
        var closeHandler = new CloseShift_Handler(
            db, tenant, cashierContext, new TestAuditLog(), service);
        var closeRes1 = await closeHandler.Handle(new CloseShift_Command
        {
            ShiftId = shift.Id,
            CountedCash = 500m,
        }, CancellationToken.None);
        Assert.True(closeRes1.IsSuccess);

        // Reopen with manager token
        var mgr = new User
        {
            TenantId = tenantId,
            Email = $"mgr-{Guid.NewGuid():N}@example.com",
            PasswordHash = "x",
            PinHash = new PasswordHasher().Hash("1234"),
            FullName = "Manager",
            Role = UserRole.StoreManager,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(mgr);
        await db.SaveChangesAsync();

        var tokenHandler = new RequestShiftReopenToken_Handler(
            db, tenant, cashierContext, new PasswordHasher());
        var tokenRes = await tokenHandler.Handle(new RequestShiftReopenToken_Command
        {
            ShiftId = shift.Id,
            ManagerEmail = mgr.Email,
            Pin = "1234",
            Reason = "Reopen to correct cash drop",
        }, CancellationToken.None);
        Assert.True(tokenRes.IsSuccess);

        var reopenHandler = new ReopenShift_Handler(
            db, tenant, cashierContext, new TestAuditLog());
        var reopenRes = await reopenHandler.Handle(new ReopenShift_Command
        {
            ShiftId = shift.Id,
            Reason = "Reopen to correct cash drop",
            ReopenApprovalTokenId = tokenRes.Data.ApprovalTokenId,
        }, CancellationToken.None);
        Assert.True(reopenRes.IsSuccess);

        // Close 2: Counted = 520 (+20 variance)
        var closeRes2 = await closeHandler.Handle(new CloseShift_Command
        {
            ShiftId = shift.Id,
            CountedCash = 520m,
            VarianceReason = "Found 20 rupee coin",
        }, CancellationToken.None);
        Assert.True(closeRes2.IsSuccess);

        var today = TestBusinessDay.Today();
        var report = await service.GetDailyReconciliationAsync(today, storeId, CancellationToken.None);

        // Only Version 2 (Counted = 520) should be included in CountedCash, NOT 500 + 520
        Assert.Equal(520m, report.CountedCash);
        Assert.Equal(500m, report.ExpectedCash);
        Assert.Equal(20m, report.Variance);
    }

    [Fact]
    public async Task NonEmptySalesAndTaxLines_AggregatedAccurately()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        await SeedOpenShift(db, tenantId, storeId, cashierId, 500m);

        var sale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            SubTotal = 200m,
            TaxableTotal = 200m,
            GstTotal = 36m,
            GrandTotal = 236m,
            CreatedAt = DateTime.UtcNow,
        };
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        var payment = new Payment
        {
            TenantId = tenantId,
            SaleId = sale.Id,
            TotalAmount = 236m,
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();

        db.PaymentSplits.Add(new PaymentSplit
        {
            TenantId = tenantId,
            PaymentId = payment.Id,
            PaymentMode = PaymentMode.Cash,
            Amount = 236m,
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);
        var today = TestBusinessDay.Today();

        var report = await service.GetDailyReconciliationAsync(today, storeId, CancellationToken.None);

        Assert.Equal(200m, report.SalesNet);
        Assert.Equal(36m, report.SalesTax);
        Assert.Equal(236m, report.SalesGross);
        Assert.Equal(236m, report.CashSales);
        Assert.Equal(736m, report.ExpectedCash); // 500 float + 236 cash sale
    }

    [Fact]
    public async Task RefundCash_DecreasesExpectedCash()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        await SeedOpenShift(db, tenantId, storeId, cashierId, 500m);

        var sale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            SubTotal = 100m,
            TaxableTotal = 100m,
            GstTotal = 18m,
            GrandTotal = 118m,
            CreatedAt = DateTime.UtcNow,
        };
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        var saleReturn = new SaleReturn
        {
            TenantId = tenantId,
            OriginalSaleId = sale.Id,
            ProcessedByUserId = cashierId,
            TotalRefundableAmount = 118m,
            Status = ReturnStatus.Approved,
            ReturnDate = DateTime.UtcNow,
        };
        db.SaleReturns.Add(saleReturn);
        await db.SaveChangesAsync();

        db.RefundTransactions.Add(new RefundTransaction
        {
            TenantId = tenantId,
            SaleReturnId = saleReturn.Id,
            RefundMode = PaymentMode.Cash,
            RefundAmount = 118m,
            ProcessedByUserId = cashierId,
            RefundedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);
        var today = TestBusinessDay.Today();

        var report = await service.GetDailyReconciliationAsync(today, storeId, CancellationToken.None);

        Assert.Equal(118m, report.ReturnsNet);
        Assert.Equal(118m, report.RefundCash);
        Assert.Equal(382m, report.ExpectedCash); // 500 float - 118 refund
    }

    [Fact]
    public async Task SupplierPaymentCash_DecreasesExpectedCash()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        await SeedOpenShift(db, tenantId, storeId, cashierId, 500m);

        var supplier = new BoutiquePOS.Domain.Entities.Supplier.Supplier
        {
            TenantId = tenantId,
            Name = "Wholesale Supplier",
            IsActive = true,
        };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        db.SupplierPayments.Add(new BoutiquePOS.Domain.Entities.Purchasing.SupplierPayment
        {
            TenantId = tenantId,
            SupplierId = supplier.Id,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
            PostedAt = DateTime.UtcNow,
            PostedByUserId = cashierId,
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);
        var today = TestBusinessDay.Today();

        var report = await service.GetDailyReconciliationAsync(today, storeId, CancellationToken.None);

        Assert.Equal(100m, report.SupplierPaymentCash);
        Assert.Equal(400m, report.ExpectedCash); // 500 float - 100 supplier payment
    }

    [Fact]
    public async Task StoreFilter_OnlyIncludesShiftsMatchingStoreId()
    {
        var tenantId = Guid.NewGuid();
        var storeA = Guid.NewGuid();
        var storeB = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var cashier2  = await SeedCashier(db, tenantId);

        // Legacy (pre-P0-6) data may span stores; the report still filters by store.
        // C4 P0-6 allows one open shift per cashier, so two cashiers are used.
        await SeedOpenShift(db, tenantId, storeA, cashierId, 300m);
        await SeedOpenShift(db, tenantId, storeB, cashier2, 700m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);
        var today = TestBusinessDay.Today();

        var reportA = await service.GetDailyReconciliationAsync(today, storeA, CancellationToken.None);
        Assert.Equal(300m, reportA.OpeningFloat);

        var reportB = await service.GetDailyReconciliationAsync(today, storeB, CancellationToken.None);
        Assert.Equal(700m, reportB.OpeningFloat);
    }

    [Fact]
    public async Task ApprovalsConsumedToday_CountsConsumedTokensOnDate()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        await SeedOpenShift(db, tenantId, storeId, cashierId, 500m);

        db.ApprovalTokens.Add(new ApprovalToken
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            ManagerUserId = cashierId,
            Purpose = ApprovalPurpose.SaleDiscount,
            IssuedAt = DateTime.UtcNow.AddMinutes(-5),
            ExpiresAt = DateTime.UtcNow.AddMinutes(5),
            ConsumedAt = DateTime.UtcNow.AddMinutes(-1),
        });
        db.ApprovalTokens.Add(new ApprovalToken
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            ManagerUserId = cashierId,
            Purpose = ApprovalPurpose.BillDiscrepancy,
            IssuedAt = DateTime.UtcNow.AddMinutes(-10),
            ExpiresAt = DateTime.UtcNow.AddMinutes(5),
            ConsumedAt = DateTime.UtcNow.AddMinutes(-2),
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);
        var today = TestBusinessDay.Today();

        var report = await service.GetDailyReconciliationAsync(today, storeId, CancellationToken.None);
        Assert.Equal(2m, report.ApprovalsConsumedToday);
    }

    [Fact]
    public async Task QueryEndpoint_Handler_ReturnsSuccessWithPopulatedReport()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        await SeedOpenShift(db, tenantId, storeId, cashierId, 500m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);
        // W5.1-0a: the handler checks the whole-business rule; this tenant has no shops (single store), so it is allowed.
        var handler = new GetDailyReconciliation_Handler(service, db, tenant, new TestUserContext { UserId = cashierId });

        // Validation failure for empty store
        var failRes = await handler.Handle(new GetDailyReconciliation_Query
        {
            BusinessDate = TestBusinessDay.Today(),
            StoreId = Guid.Empty,
        }, CancellationToken.None);
        Assert.False(failRes.IsSuccess);
        Assert.Equal("StoreId is required.", failRes.Error);

        // Success for valid store
        var successRes = await handler.Handle(new GetDailyReconciliation_Query
        {
            BusinessDate = TestBusinessDay.Today(),
            StoreId = storeId,
        }, CancellationToken.None);
        Assert.True(successRes.IsSuccess);
        Assert.Equal(500m, successRes.Data.ExpectedCash);
    }

    // ------------------------------------------------------------------
    // Business-date attribution regression tests (cutoff-spanning shifts).
    // Day1 = 2026-12-02, Day2 = 2026-12-03, default cutoff 04:00 Asia/Kolkata
    // (IST = UTC+5:30). All timestamps below are explicit UTC instants chosen
    // so their resolved business date is unambiguous and independent of
    // wall-clock "now".
    // ------------------------------------------------------------------

    private static readonly DateOnly Day1 = new(2026, 12, 2);
    private static readonly DateOnly Day2 = new(2026, 12, 3);

    // 10:00 IST Dec-2 -> safely Day1 (well after the 04:00 cutoff, same calendar day)
    private static readonly DateTime Day1Utc =
        DateTime.SpecifyKind(new DateTime(2026, 12, 2, 4, 30, 0), DateTimeKind.Utc);

    // 10:00 IST Dec-3 -> safely Day2
    private static readonly DateTime Day2Utc =
        DateTime.SpecifyKind(new DateTime(2026, 12, 3, 4, 30, 0), DateTimeKind.Utc);

    // 03:59 IST Dec-3 (1 minute before cutoff) -> resolves to Day1
    private static readonly DateTime JustBeforeCutoffUtc =
        DateTime.SpecifyKind(new DateTime(2026, 12, 2, 22, 29, 0), DateTimeKind.Utc);

    // 04:01 IST Dec-3 (1 minute after cutoff) -> resolves to Day2
    private static readonly DateTime JustAfterCutoffUtc =
        DateTime.SpecifyKind(new DateTime(2026, 12, 2, 22, 31, 0), DateTimeKind.Utc);

    private static async Task<Guid> SeedCashSale(
        BoutiqueDbContext db, Guid tenantId, Guid cashierId, Guid shiftId,
        DateTime createdAtUtc, decimal net, decimal gst, PaymentMode mode = PaymentMode.Cash)
    {
        var sale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            ShiftId = shiftId,
            SubTotal = net,
            TaxableTotal = net,
            GstTotal = gst,
            GrandTotal = net + gst,
            CreatedAt = createdAtUtc,
        };
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        var payment = new Payment
        {
            TenantId = tenantId,
            SaleId = sale.Id,
            TotalAmount = net + gst,
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();

        db.PaymentSplits.Add(new PaymentSplit
        {
            TenantId = tenantId,
            PaymentId = payment.Id,
            PaymentMode = mode,
            Amount = net + gst,
        });
        await db.SaveChangesAsync();
        return sale.Id;
    }

    [Fact]
    public async Task ShiftOpensJustBeforeCutoff_TxnJustBeforeCutoff_SameBusinessDate()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, JustBeforeCutoffUtc, Day1);

        await SeedCashSale(db, tenantId, cashierId, shift.Id, JustBeforeCutoffUtc, 200m, 36m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var report = await service.GetDailyReconciliationAsync(Day1, storeId, CancellationToken.None);
        Assert.Equal(236m, report.CashSales);
        Assert.Equal(236m, report.SalesGross);
        Assert.Equal(736m, report.ExpectedCash);
    }

    [Fact]
    public async Task ShiftOpensJustAfterCutoff_TxnJustAfterCutoff_SameBusinessDate()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, JustAfterCutoffUtc, Day2);

        await SeedCashSale(db, tenantId, cashierId, shift.Id, JustAfterCutoffUtc, 200m, 36m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var report = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        Assert.Equal(236m, report.CashSales);
        Assert.Equal(236m, report.SalesGross);
        Assert.Equal(736m, report.ExpectedCash);
    }

    [Fact]
    public async Task ShiftSpansCutoff_CashSaleOnDay2_AttributedToDay2NotDay1()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        // Shift opens on Day1 and is still open when the Day2 sale posts.
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, Day1Utc, Day1);

        await SeedCashSale(db, tenantId, cashierId, shift.Id, Day2Utc, 1500m, 180m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var reportDay1 = await service.GetDailyReconciliationAsync(Day1, storeId, CancellationToken.None);
        Assert.Equal(0m, reportDay1.CashSales);
        Assert.Equal(0m, reportDay1.SalesGross);
        Assert.Equal(500m, reportDay1.OpeningFloat);
        Assert.Equal(500m, reportDay1.ExpectedCash); // float only; the sale belongs to Day2

        var reportDay2 = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        Assert.Equal(1680m, reportDay2.CashSales);
        Assert.Equal(1680m, reportDay2.SalesGross);
        Assert.Equal(0m, reportDay2.OpeningFloat); // float was counted in on Day1, not re-shown on Day2
        Assert.Equal(1680m, reportDay2.ExpectedCash);
    }

    [Fact]
    public async Task ShiftSpansCutoff_CashAndNonCashSaleOnDay2_OnlyCashCounted()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, Day1Utc, Day1);

        await SeedCashSale(db, tenantId, cashierId, shift.Id, Day2Utc, 100m, 18m, PaymentMode.Cash);
        await SeedCashSale(db, tenantId, cashierId, shift.Id, Day2Utc, 200m, 36m, PaymentMode.UPI);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var report = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        Assert.Equal(118m, report.CashSales);          // only the cash sale
        Assert.Equal(354m, report.SalesGross);          // both sales (118 + 236)
        Assert.Equal(118m, report.ExpectedCash);         // 0 float + 118 cash
    }

    [Fact]
    public async Task ShiftSpansCutoff_ExchangeWithExtraCash_AttributedToDay2()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        // Shift opened Day1, still open; exchange processed Day2 (the reported scenario).
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, Day1Utc, Day1);

        // Return side: Tshirt 399 + 19.95 GST = 418.95, refunded via ExchangeCredit.
        var originalSale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            ShiftId = shift.Id,
            SubTotal = 399m,
            TaxableTotal = 399m,
            GstTotal = 19.95m,
            GrandTotal = 418.95m,
            CreatedAt = Day1Utc,
        };
        db.Sales.Add(originalSale);
        await db.SaveChangesAsync();

        var saleReturn = new SaleReturn
        {
            TenantId = tenantId,
            OriginalSaleId = originalSale.Id,
            ProcessedByUserId = cashierId,
            TotalRefundableAmount = 418.95m,
            Status = ReturnStatus.Approved,
            ReturnDate = Day2Utc,
        };
        db.SaleReturns.Add(saleReturn);
        await db.SaveChangesAsync();

        db.RefundTransactions.Add(new RefundTransaction
        {
            TenantId = tenantId,
            SaleReturnId = saleReturn.Id,
            ShiftId = shift.Id,
            RefundMode = PaymentMode.ExchangeCredit,
            RefundAmount = 418.95m,
            ProcessedByUserId = cashierId,
            RefundedAt = Day2Utc,
        });
        await db.SaveChangesAsync();

        // Replacement side: Kurthi 1500 + 180 GST = 1680, tendered as
        // ExchangeCredit(418.95) + Cash(1261.05), posted Day2.
        var replacementSale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            ShiftId = shift.Id,
            SubTotal = 1500m,
            TaxableTotal = 1500m,
            GstTotal = 180m,
            GrandTotal = 1680m,
            CreatedAt = Day2Utc,
        };
        db.Sales.Add(replacementSale);
        await db.SaveChangesAsync();

        var replacementPayment = new Payment
        {
            TenantId = tenantId,
            SaleId = replacementSale.Id,
            TotalAmount = 1680m,
        };
        db.Payments.Add(replacementPayment);
        await db.SaveChangesAsync();

        db.PaymentSplits.Add(new PaymentSplit
        {
            TenantId = tenantId,
            PaymentId = replacementPayment.Id,
            PaymentMode = PaymentMode.ExchangeCredit,
            Amount = 418.95m,
        });
        db.PaymentSplits.Add(new PaymentSplit
        {
            TenantId = tenantId,
            PaymentId = replacementPayment.Id,
            PaymentMode = PaymentMode.Cash,
            Amount = 1261.05m,
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var reportDay1 = await service.GetDailyReconciliationAsync(Day1, storeId, CancellationToken.None);
        Assert.Equal(0m, reportDay1.CashSales);
        Assert.Equal(0m, reportDay1.RefundCash); // ExchangeCredit refund, not Cash - irrelevant either day
        Assert.Equal(418.95m, reportDay1.SalesGross); // the ORIGINAL sale, posted Day1

        var reportDay2 = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        Assert.Equal(1261.05m, reportDay2.CashSales);       // the Cash split of the replacement sale
        Assert.Equal(1680m, reportDay2.SalesGross);         // the replacement sale
        Assert.Equal(418.95m, reportDay2.ReturnsNet);       // the return, posted Day2
        Assert.Equal(1261.05m, reportDay2.ExpectedCash);    // 0 float (Day1's float) + 1261.05 cash
    }

    [Fact]
    public async Task ShiftSpansCutoff_CashRefund_AttributedToDay2()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, Day1Utc, Day1);

        var sale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            ShiftId = shift.Id,
            SubTotal = 100m,
            TaxableTotal = 100m,
            GstTotal = 18m,
            GrandTotal = 118m,
            CreatedAt = Day1Utc,
        };
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        var salePayment = new Payment { TenantId = tenantId, SaleId = sale.Id, TotalAmount = 118m };
        db.Payments.Add(salePayment);
        await db.SaveChangesAsync();
        db.PaymentSplits.Add(new PaymentSplit
        {
            TenantId = tenantId,
            PaymentId = salePayment.Id,
            PaymentMode = PaymentMode.Cash,
            Amount = 118m,
        });
        await db.SaveChangesAsync();

        var saleReturn = new SaleReturn
        {
            TenantId = tenantId,
            OriginalSaleId = sale.Id,
            ProcessedByUserId = cashierId,
            TotalRefundableAmount = 118m,
            Status = ReturnStatus.Approved,
            ReturnDate = Day2Utc,
        };
        db.SaleReturns.Add(saleReturn);
        await db.SaveChangesAsync();

        db.RefundTransactions.Add(new RefundTransaction
        {
            TenantId = tenantId,
            SaleReturnId = saleReturn.Id,
            ShiftId = shift.Id,
            RefundMode = PaymentMode.Cash,
            RefundAmount = 118m,
            ProcessedByUserId = cashierId,
            RefundedAt = Day2Utc,
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var reportDay1 = await service.GetDailyReconciliationAsync(Day1, storeId, CancellationToken.None);
        Assert.Equal(118m, reportDay1.CashSales);
        Assert.Equal(0m, reportDay1.RefundCash);
        Assert.Equal(618m, reportDay1.ExpectedCash); // 500 float + 118 cash sale, refund belongs to Day2

        var reportDay2 = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        Assert.Equal(118m, reportDay2.RefundCash);
        Assert.Equal(-118m, reportDay2.ExpectedCash); // 0 float + 0 sales - 118 refund
    }

    [Fact]
    public async Task ShiftSpansCutoff_PaidInPaidOut_UseCashMovementBusinessDate()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, Day1Utc, Day1);

        // Seeded directly (not via RecordCashMovement_Handler) so BusinessDate is
        // deterministic Day2, independent of wall-clock "now" at test-run time.
        // CashMovement.BusinessDate is already a real, persisted, stamped-at-insert
        // column (RecordCashMovement_Handler.cs line 72); this test proves the
        // report actually reads it, which it currently does not for PaidIn/PaidOut.
        db.CashMovements.Add(new CashMovement
        {
            TenantId = tenantId,
            ShiftId = shift.Id,
            Type = CashMovementType.PaidIn,
            Reason = CashMovementReason.FloatAdjustment,
            Amount = 100m,
            BusinessDate = Day2,
            OccurredAt = Day2Utc,
            RecordedByUserId = cashierId,
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var reportDay1 = await service.GetDailyReconciliationAsync(Day1, storeId, CancellationToken.None);
        Assert.Equal(0m, reportDay1.PaidIn);

        var reportDay2 = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        Assert.Equal(100m, reportDay2.PaidIn);
    }

    [Fact]
    public async Task ShiftSpansCutoff_SupplierPaymentCash_AttributedToDay2()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, Day1Utc, Day1);

        var supplier = new BoutiquePOS.Domain.Entities.Supplier.Supplier
        {
            TenantId = tenantId,
            Name = "Wholesale Supplier",
            IsActive = true,
        };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        db.SupplierPayments.Add(new BoutiquePOS.Domain.Entities.Purchasing.SupplierPayment
        {
            TenantId = tenantId,
            SupplierId = supplier.Id,
            ShiftId = shift.Id,
            PaymentDate = Day2,
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
            PostedAt = Day2Utc,
            PostedByUserId = cashierId,
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var reportDay1 = await service.GetDailyReconciliationAsync(Day1, storeId, CancellationToken.None);
        Assert.Equal(0m, reportDay1.SupplierPaymentCash);

        var reportDay2 = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        Assert.Equal(100m, reportDay2.SupplierPaymentCash);
        Assert.Equal(-100m, reportDay2.ExpectedCash); // 0 float - 100 supplier payment
    }

    [Fact]
    public async Task ShiftSpansCutoff_CustomerCollectionCash_AttributedToDay2()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, Day1Utc, Day1);

        var cust = new Customer
        {
            TenantId = tenantId,
            Name = "Credit Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N").Substring(0, 9),
            IsActive = true,
        };
        db.Customers.Add(cust);
        await db.SaveChangesAsync();

        db.CustomerCollections.Add(new CustomerCollection
        {
            TenantId = tenantId,
            CustomerId = cust.Id,
            CollectedByUserId = cashierId,
            ShiftId = shift.Id,
            Amount = 30m,
            PaymentMode = PaymentMode.Cash,
            CollectedAt = Day2Utc,
            IdempotencyKey = Guid.NewGuid(),
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var reportDay1 = await service.GetDailyReconciliationAsync(Day1, storeId, CancellationToken.None);
        Assert.Equal(0m, reportDay1.CollectionCash);

        var reportDay2 = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        Assert.Equal(30m, reportDay2.CollectionCash);
        Assert.Equal(30m, reportDay2.ExpectedCash); // 0 float + 30 collection
    }

    [Fact]
    public async Task ShiftSpansCutoff_VoidedSale_ExcludedFromBothDays()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var shift = await SeedOpenShift(db, tenantId, storeId, cashierId, 500m, Day1Utc, Day1);

        var sale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            ShiftId = shift.Id,
            SubTotal = 100m,
            TaxableTotal = 100m,
            GstTotal = 18m,
            GrandTotal = 118m,
            CreatedAt = Day2Utc,
            VoidedAt = Day2Utc.AddMinutes(5),
        };
        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        var payment = new Payment { TenantId = tenantId, SaleId = sale.Id, TotalAmount = 118m };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        db.PaymentSplits.Add(new PaymentSplit
        {
            TenantId = tenantId,
            PaymentId = payment.Id,
            PaymentMode = PaymentMode.Cash,
            Amount = 118m,
        });
        await db.SaveChangesAsync();

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var reportDay2 = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        Assert.Equal(0m, reportDay2.CashSales); // voided sale's cash split is excluded (s.VoidedAt == null filter)
        Assert.Equal(0m, reportDay2.SalesGross);
    }

    [Fact]
    public async Task TwoShiftsSameStoreDifferentBusinessDates_NoDoubleCounting()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierA = await SeedCashier(db, tenantId);
        var cashierB = await SeedCashier(db, tenantId);

        // Shift A: opened Day1, still open, with a Day2-dated sale.
        var shiftA = await SeedOpenShift(db, tenantId, storeId, cashierA, 500m, Day1Utc, Day1);
        await SeedCashSale(db, tenantId, cashierA, shiftA.Id, Day2Utc, 100m, 18m);

        // Shift B: a separate cashier opens fresh on Day2 with its own cash sale.
        var shiftB = await SeedOpenShift(db, tenantId, storeId, cashierB, 300m, Day2Utc, Day2);
        await SeedCashSale(db, tenantId, cashierB, shiftB.Id, Day2Utc, 50m, 9m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var reportDay2 = await service.GetDailyReconciliationAsync(Day2, storeId, CancellationToken.None);
        // Both shifts' Day2 cash sums together, exactly once each (P0-6 guarantee preserved).
        Assert.Equal(118m + 59m, reportDay2.CashSales);
        Assert.Equal(300m, reportDay2.OpeningFloat); // only Shift B opened on Day2
    }

    [Fact]
    public async Task DifferentStoresSameTenant_RemainIsolated_WithSpanningShift()
    {
        var tenantId = Guid.NewGuid();
        var storeA = Guid.NewGuid();
        var storeB = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierA = await SeedCashier(db, tenantId);
        var cashierB = await SeedCashier(db, tenantId);

        var shiftA = await SeedOpenShift(db, tenantId, storeA, cashierA, 500m, Day1Utc, Day1);
        await SeedCashSale(db, tenantId, cashierA, shiftA.Id, Day2Utc, 100m, 18m);

        var shiftB = await SeedOpenShift(db, tenantId, storeB, cashierB, 700m, Day1Utc, Day1);
        await SeedCashSale(db, tenantId, cashierB, shiftB.Id, Day2Utc, 200m, 36m);

        var tenant = new TestTenantContext { TenantId = tenantId };
        var service = new DailyReconciliationService(db, tenant);

        var reportA = await service.GetDailyReconciliationAsync(Day2, storeA, CancellationToken.None);
        Assert.Equal(118m, reportA.CashSales);

        var reportB = await service.GetDailyReconciliationAsync(Day2, storeB, CancellationToken.None);
        Assert.Equal(236m, reportB.CashSales);
    }

    // GAP-W7-005: fixed instants, no wall clock. 04:30 IST on 31 Dec is 23:00 UTC on 30 Dec:
    // the UTC date is still the 30th, but the money belongs to business day 31 Dec.
    // 03:59:59 IST (22:29:59 UTC) still belongs to 30 Dec (cutoff 04:00).
    [Fact]
    public async Task EarlyMorningWindow_0400To0530Ist_ReportsOnTheShopBusinessDay_NotTheUtcDate()
    {
        var tenantId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        using var db = NewDb(tenantId);
        var cashierId = await SeedCashier(db, tenantId);
        var cust = new Customer
        {
            TenantId = tenantId,
            Name = "Window Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N").Substring(0, 9),
            IsActive = true,
        };
        db.Customers.Add(cust);
        await db.SaveChangesAsync();

        var inWindow = new DateTime(2026, 12, 30, 23, 0, 0, DateTimeKind.Utc);       // 31 Dec 04:30 IST
        var beforeCutoff = new DateTime(2026, 12, 30, 22, 29, 59, DateTimeKind.Utc); // 31 Dec 03:59:59 IST
        Assert.Equal(new DateOnly(2026, 12, 30), DateOnly.FromDateTime(inWindow));   // the UTC date the old tests used
        Assert.Equal(new DateOnly(2026, 12, 31), TestBusinessDay.Of(inWindow));
        Assert.Equal(new DateOnly(2026, 12, 30), TestBusinessDay.Of(beforeCutoff));

        db.CustomerCollections.Add(new CustomerCollection
        {
            TenantId = tenantId, CustomerId = cust.Id, CollectedByUserId = cashierId,
            Amount = 50m, PaymentMode = PaymentMode.UPI, CollectedAt = inWindow, IdempotencyKey = Guid.NewGuid(),
        });
        db.CustomerCollections.Add(new CustomerCollection
        {
            TenantId = tenantId, CustomerId = cust.Id, CollectedByUserId = cashierId,
            Amount = 7m, PaymentMode = PaymentMode.UPI, CollectedAt = beforeCutoff, IdempotencyKey = Guid.NewGuid(),
        });
        await db.SaveChangesAsync();

        var service = new DailyReconciliationService(db, new TestTenantContext { TenantId = tenantId });
        var day31 = await service.GetDailyReconciliationAsync(new DateOnly(2026, 12, 31), storeId, CancellationToken.None);
        var day30 = await service.GetDailyReconciliationAsync(new DateOnly(2026, 12, 30), storeId, CancellationToken.None);

        Assert.Equal(50m, day31.CollectionNonCash);
        Assert.Equal(7m, day30.CollectionNonCash);
    }
}
