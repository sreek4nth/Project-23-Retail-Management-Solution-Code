using System.Text.Json;
using BoutiquePOS.Application.Features.DayBook;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Application.Features.Shifts.RecordCashMovement;
using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W4 slice 4 (NR-18, NR-16, NR-17, CTL-04; check W4-03). The printable DayBook of a shop:
//   - mixed tender: cash, UPI, credit sale; old dues in cash and UPI; supplier payment in cash and by UPI; a cash
//     expense and a UPI expense; a paid-in; a cash count with a shortage. The drawer, non-cash and credit are kept
//     apart, the expected cash is the same figure the C4 shift close computes, and the shortage stays a variance;
//   - a cash expense comes out of the recorder's own open shift and is not counted twice (expense, not paid-out);
//     a UPI/card expense is owner/manager only;
//   - the day closes only when every shift is closed; the close is version 1; a posting after the close is listed
//     as a late posting and a change against version 1, which is kept unchanged; closing again needs a note and
//     makes version 2;
//   - a collection one minute before the business-day cutoff belongs to that day, one minute after to the next;
//   - denied: a cashier cannot see or close the DayBook; a manager cannot see or post for a shop not granted.
// SYNTHETIC entities, shops, people and amounts only.
public class W4_DayBook_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, As Manager, As Cashier, Guid ShopA, Guid ShopB, Guid CustomerId, Guid SupplierId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static DateOnly Today => BusinessDayResolver.GetBusinessDate(DateTime.UtcNow, new ShopConfiguration());

    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var manager = new As(Guid.NewGuid(), "StoreManager");
        var cashier = new As(Guid.NewGuid(), "Cashier");
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.AddRange(
            new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true },
            new User { Id = manager.UserId, TenantId = tid, Email = $"manager-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Manager", Role = UserRole.StoreManager, IsActive = true },
            new User { Id = cashier.UserId, TenantId = tid, Email = $"cashier-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Cashier", Role = UserRole.Cashier, IsActive = true });
        var a = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
        var b = new LegalEntity { TenantId = tid, Name = "Synthetic Paints B Traders" };
        var shopA = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "C1", Name = "Synthetic main shop" };
        var shopB = new Shop { TenantId = tid, LegalEntityId = b.Id, Code = "C2", Name = "Synthetic second shop" };
        db.LegalEntities.AddRange(a, b);
        db.Shops.AddRange(shopA, shopB);
        db.UserShopGrants.AddRange(
            new UserShopGrant { TenantId = tid, UserId = manager.UserId, ShopId = shopA.Id, Capability = ShopCapability.View, GrantedByUserId = owner.UserId },
            new UserShopGrant { TenantId = tid, UserId = cashier.UserId, ShopId = shopA.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId });
        var customer = new Customer { TenantId = tid, Name = "Synthetic painter", MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true };
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W4-4", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        db.Customers.Add(customer);
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, manager, cashier, shopA.Id, shopB.Id, customer.Id, supplier.Id);
    }

    private static async Task<Shift> OpenShiftAsync(BoutiqueDbContext db, Seeded s, Guid shopId, decimal openingFloat)
    {
        var shift = new Shift
        {
            TenantId = s.Tenant.TenantId, StoreId = Guid.NewGuid(), ShopId = shopId, CashierUserId = s.Cashier.UserId,
            OpenedByUserId = s.Cashier.UserId, OpenedAt = DateTime.UtcNow, BusinessDate = Today, OpeningFloat = openingFloat,
            Status = ShiftStatus.Open,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift;
    }

    private static void AddSale(BoutiqueDbContext db, Guid tenantId, Guid cashierId, Guid? shiftId, Guid shopId, params (PaymentMode Mode, decimal Amount)[] tenders)
    {
        var total = tenders.Sum(t => t.Amount);
        var sale = new Sale { TenantId = tenantId, CashierUserId = cashierId, ShiftId = shiftId, ShopId = shopId, SubTotal = total, TaxableTotal = total, GrandTotal = total };
        var payment = new Payment { TenantId = tenantId, SaleId = sale.Id, TotalAmount = total };
        db.Sales.Add(sale);
        db.Payments.Add(payment);
        foreach (var t in tenders)
            db.PaymentSplits.Add(new PaymentSplit { TenantId = tenantId, PaymentId = payment.Id, PaymentMode = t.Mode, Amount = t.Amount });
    }

    private static RecordExpense_Command Expense(string category, decimal amount, PaymentMode mode, Guid? shopId = null) =>
        new() { Category = category, Description = "Synthetic expense", Amount = amount, PaymentMode = mode, ShopId = shopId, Reference = mode == PaymentMode.Cash ? null : "UPI-SYN-" + Guid.NewGuid().ToString("N")[..6] };

    private static async Task<DayBookReport> BookAsync(BoutiqueDbContext db, Seeded s, As who, Guid shopId, DateOnly date)
    {
        db.ChangeTracker.Clear();
        var r = await new GetDayBook_Handler(db, s.Tenant, who).Handle(new GetDayBook_Query { ShopId = shopId, BusinessDate = date }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!;
    }

    private static decimal Line(DayBookReport r, string key) =>
        r.Drawer.Concat(r.NonCash).Concat(r.Credit).Single(l => l.Key == key).Amount;

    [PostgreSqlC1Fact]
    public async Task Mixed_day_keeps_drawer_noncash_and_credit_apart_and_records_the_shortage()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-4-mixed");
        var tid = s.Tenant.TenantId;
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var shift = await OpenShiftAsync(db, s, s.ShopA, 1000m);

        // Sales: cash 500 + UPI 300 in shop A; a credit sale of 200; a cash sale of 999 in shop B (not in A's book).
        AddSale(db, tid, s.Cashier.UserId, shift.Id, s.ShopA, (PaymentMode.Cash, 500m), (PaymentMode.UPI, 300m));
        AddSale(db, tid, Guid.NewGuid(), null, s.ShopB, (PaymentMode.Cash, 999m));
        db.CustomerLedgers.Add(new CustomerLedger
        {
            TenantId = tid, CustomerId = s.CustomerId, State = CustomerLedgerState.Posted, ReferenceType = "Sale", ReferenceId = Guid.NewGuid(),
            AmountDelta = 200m, BalanceAfter = 200m, PostedAt = DateTime.UtcNow, ShopId = s.ShopA,
        });
        // Old dues: 150 in cash (drawer), 50 by UPI.
        db.CustomerCollections.AddRange(
            new CustomerCollection { TenantId = tid, CustomerId = s.CustomerId, CollectedByUserId = s.Cashier.UserId, Amount = 150m, UnappliedAmount = 150m, PaymentMode = PaymentMode.Cash, ShiftId = shift.Id, ShopId = s.ShopA },
            new CustomerCollection { TenantId = tid, CustomerId = s.CustomerId, CollectedByUserId = s.Cashier.UserId, Amount = 50m, UnappliedAmount = 50m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-1", ShopId = s.ShopA });
        // Supplier payments: 100 in cash from the drawer, 70 by UPI.
        db.SupplierPayments.AddRange(
            new SupplierPayment { TenantId = tid, SupplierId = s.SupplierId, PaymentDate = Today, Amount = 100m, PaymentMode = PaymentMode.Cash, PostedByUserId = s.Cashier.UserId, ShiftId = shift.Id, ShopId = s.ShopA },
            new SupplierPayment { TenantId = tid, SupplierId = s.SupplierId, PaymentDate = Today, Amount = 70m, PaymentMode = PaymentMode.UPI, Reference = "NEFT-SYN-1", PostedByUserId = s.Owner.UserId, ShopId = s.ShopA });
        await db.SaveChangesAsync();

        // Expenses: cashier 80 cash from own shift (allowed); cashier by UPI (refused); owner cash without a shift
        // (refused); owner 40 by UPI (allowed); manager for shop B (refused, no grant).
        db.ChangeTracker.Clear();
        var cashExpense = await new RecordExpense_Handler(db, s.Tenant, s.Cashier, new NoAudit()).Handle(Expense("Tea and snacks", 80m, PaymentMode.Cash), default);
        Assert.True(cashExpense.IsSuccess, cashExpense.Error);
        Assert.True(cashExpense.Data!.FromDrawer);
        Assert.Equal(s.ShopA, cashExpense.Data.ShopId);

        db.ChangeTracker.Clear();
        var cashierUpi = await new RecordExpense_Handler(db, s.Tenant, s.Cashier, new NoAudit()).Handle(Expense("Courier", 40m, PaymentMode.UPI), default);
        Assert.False(cashierUpi.IsSuccess);
        Assert.Equal(ExpenseErrors.Forbidden, cashierUpi.Code);

        db.ChangeTracker.Clear();
        var ownerCash = await new RecordExpense_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(Expense("Courier", 40m, PaymentMode.Cash, s.ShopA), default);
        Assert.False(ownerCash.IsSuccess);
        Assert.Equal(ShiftGuard.NoOpenShiftCode, ownerCash.Code);

        db.ChangeTracker.Clear();
        var ownerUpi = await new RecordExpense_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(Expense("Courier", 40m, PaymentMode.UPI, s.ShopA), default);
        Assert.True(ownerUpi.IsSuccess, ownerUpi.Error);
        Assert.False(ownerUpi.Data!.FromDrawer);

        db.ChangeTracker.Clear();
        var managerOtherShop = await new RecordExpense_Handler(db, s.Tenant, s.Manager, new NoAudit()).Handle(Expense("Courier", 10m, PaymentMode.UPI, s.ShopB), default);
        Assert.False(managerOtherShop.IsSuccess);
        Assert.Equal(ExpenseErrors.ShopNotAllowed, managerOtherShop.Code);

        db.ChangeTracker.Clear();
        var paidIn = await new RecordCashMovement_Handler(db, s.Tenant, s.Cashier, new NoAudit()).Handle(new RecordCashMovement_Command
        {
            ShiftId = shift.Id, Type = CashMovementType.PaidIn, Reason = CashMovementReason.FloatAdjustment, Amount = 20m, OccurredAt = DateTime.UtcNow,
        }, default);
        Assert.True(paidIn.IsSuccess, paidIn.Error);

        var book = await BookAsync(db, s, s.Manager, s.ShopA, Today);
        Assert.Equal("Open", book.Status);
        Assert.Equal(1000m, Line(book, "OpeningFloat"));
        Assert.Equal(500m, Line(book, "CashSales"));
        Assert.Equal(150m, Line(book, "OldDuesCash"));
        Assert.Equal(100m, Line(book, "SupplierPaymentsCash"));
        Assert.Equal(80m, Line(book, "ExpensesCash"));
        Assert.Equal(20m, Line(book, "PaidIn"));
        Assert.Equal(0m, Line(book, "PaidOut"));                     // the cash expense is not counted twice
        Assert.Equal(1490m, book.ExpectedCash);                      // 1000 + 500 + 150 - 100 - 80 + 20
        Assert.Equal(300m, Line(book, "SalesUpi"));
        Assert.Equal(50m, Line(book, "OldDuesNonCash"));
        Assert.Equal(70m, Line(book, "SupplierPaymentsNonCash"));
        Assert.Equal(40m, Line(book, "ExpensesNonCash"));
        Assert.Equal(200m, Line(book, "CreditSales"));
        Assert.Equal(1, book.OpenShifts);
        Assert.Null(book.CountedCash);
        Assert.Equal(2, book.Expenses.Count);

        // Denied: a cashier cannot see the DayBook; a manager cannot see shop B.
        db.ChangeTracker.Clear();
        var asCashier = await new GetDayBook_Handler(db, s.Tenant, s.Cashier).Handle(new GetDayBook_Query { ShopId = s.ShopA, BusinessDate = Today }, default);
        Assert.Equal(DayBookErrors.Forbidden, asCashier.Code);
        var otherShop = await new GetDayBook_Handler(db, s.Tenant, s.Manager).Handle(new GetDayBook_Query { ShopId = s.ShopB, BusinessDate = Today }, default);
        Assert.Equal(DayBookErrors.ShopNotAllowed, otherShop.Code);

        // The day cannot close while the shift is open.
        db.ChangeTracker.Clear();
        var early = await new CloseDayBook_Handler(db, s.Tenant, s.Manager, new NoAudit()).Handle(new CloseDayBook_Command { ShopId = s.ShopA, BusinessDate = Today }, default);
        Assert.Equal(DayBookErrors.ShiftOpen, early.Code);
        Assert.Equal(0, await db.DayBookCloses.CountAsync(c => c.ShopId == s.ShopA));

        // The cashier counts 1475: 15 short. The C4 shift close expects the same 1490 as the DayBook.
        db.ChangeTracker.Clear();
        var shiftClose = await new CloseShift_Handler(db, s.Tenant, s.Cashier, new NoAudit(), new DailyReconciliationService(db, s.Tenant))
            .Handle(new CloseShift_Command { ShiftId = shift.Id, CountedCash = 1475m, VarianceReason = "Synthetic shortage" }, default);
        Assert.True(shiftClose.IsSuccess, shiftClose.Error);
        Assert.Equal(1490m, shiftClose.Data!.ExpectedCash);

        db.ChangeTracker.Clear();
        var closed = await new CloseDayBook_Handler(db, s.Tenant, s.Manager, new NoAudit()).Handle(new CloseDayBook_Command { ShopId = s.ShopA, BusinessDate = Today }, default);
        Assert.True(closed.IsSuccess, closed.Error);
        Assert.Equal("Closed", closed.Data!.Status);
        Assert.Equal(1475m, closed.Data.CountedCash);
        Assert.Equal(-15m, closed.Data.Variance);                   // recorded, not balanced away
        var v1 = Assert.Single(closed.Data.Closes);
        Assert.Equal(1, v1.Version);
        Assert.Equal(-15m, v1.Variance);
        Assert.Empty(closed.Data.LatePostings);
        Assert.Equal("Synthetic shortage", Assert.Single(closed.Data.Shifts).VarianceReason);

        // Closing again needs a note; a cashier cannot close.
        db.ChangeTracker.Clear();
        var again = await new CloseDayBook_Handler(db, s.Tenant, s.Manager, new NoAudit()).Handle(new CloseDayBook_Command { ShopId = s.ShopA, BusinessDate = Today }, default);
        Assert.Equal(DayBookErrors.NoteRequired, again.Code);
        var byCashier = await new CloseDayBook_Handler(db, s.Tenant, s.Cashier, new NoAudit()).Handle(new CloseDayBook_Command { ShopId = s.ShopA, BusinessDate = Today, Note = "Synthetic" }, default);
        Assert.Equal(DayBookErrors.Forbidden, byCashier.Code);
        Assert.Equal(1, await db.DayBookCloses.CountAsync(c => c.ShopId == s.ShopA));
    }

    [PostgreSqlC1Fact]
    public async Task A_posting_after_close_is_a_traceable_change_and_closing_again_makes_version_2()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-4-late");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var shift = await OpenShiftAsync(db, s, s.ShopA, 500m);

        db.ChangeTracker.Clear();
        var shiftClose = await new CloseShift_Handler(db, s.Tenant, s.Cashier, new NoAudit(), new DailyReconciliationService(db, s.Tenant))
            .Handle(new CloseShift_Command { ShiftId = shift.Id, CountedCash = 500m }, default);
        Assert.True(shiftClose.IsSuccess, shiftClose.Error);

        db.ChangeTracker.Clear();
        var v1 = await new CloseDayBook_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new CloseDayBook_Command { ShopId = s.ShopA, BusinessDate = Today }, default);
        Assert.True(v1.IsSuccess, v1.Error);
        Assert.Equal("Closed", v1.Data!.Status);

        await Task.Delay(20);
        db.ChangeTracker.Clear();
        var late = await new RecordExpense_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(Expense("Courier", 60m, PaymentMode.UPI, s.ShopA), default);
        Assert.True(late.IsSuccess, late.Error);

        var book = await BookAsync(db, s, s.Owner, s.ShopA, Today);
        Assert.Equal("ChangedAfterClose", book.Status);
        var posting = Assert.Single(book.LatePostings);
        Assert.Equal("Expense", posting.Kind);
        Assert.Equal(-60m, posting.Amount);
        var change = Assert.Single(book.Changes);
        Assert.Equal("ExpensesNonCash", change.Key);
        Assert.Equal(0m, change.AtClose);
        Assert.Equal(60m, change.Now);

        // Closing again: refused without a note; with a note it is version 2 and version 1 stays as it was.
        db.ChangeTracker.Clear();
        var noNote = await new CloseDayBook_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new CloseDayBook_Command { ShopId = s.ShopA, BusinessDate = Today, Note = " " }, default);
        Assert.Equal(DayBookErrors.NoteRequired, noNote.Code);

        db.ChangeTracker.Clear();
        var v2 = await new CloseDayBook_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new CloseDayBook_Command { ShopId = s.ShopA, BusinessDate = Today, Note = "Courier paid by UPI after close" }, default);
        Assert.True(v2.IsSuccess, v2.Error);
        Assert.Equal("Closed", v2.Data!.Status);
        Assert.Empty(v2.Data.LatePostings);
        Assert.Equal(new[] { 1, 2 }, v2.Data.Closes.Select(c => c.Version).ToArray());
        Assert.Equal("Courier paid by UPI after close", v2.Data.Closes[1].Note);

        db.ChangeTracker.Clear();
        var rows = await db.DayBookCloses.AsNoTracking().Where(c => c.ShopId == s.ShopA).OrderBy(c => c.Version).ToListAsync();
        Assert.Equal(rows[0].Id, rows[1].SupersedesCloseId);
        Assert.Equal(0m, JsonSerializer.Deserialize<Dictionary<string, decimal>>(rows[0].TotalsJson)!["ExpensesNonCash"]);
        Assert.Equal(60m, JsonSerializer.Deserialize<Dictionary<string, decimal>>(rows[1].TotalsJson)!["ExpensesNonCash"]);
    }

    [PostgreSqlC1Fact]
    public async Task The_cutoff_decides_the_day_and_a_future_day_cannot_close()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-4-cutoff");
        var tid = s.Tenant.TenantId;
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        // First minute that belongs to the day after "yesterday", by the approved cutoff rule.
        var config = new ShopConfiguration();
        var day = Today.AddDays(-1);
        var t = DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc).AddHours(-12);
        while (BusinessDayResolver.GetBusinessDate(t, config) <= day) t = t.AddMinutes(1);

        db.CustomerCollections.AddRange(
            new CustomerCollection { TenantId = tid, CustomerId = s.CustomerId, CollectedByUserId = s.Owner.UserId, Amount = 11m, UnappliedAmount = 11m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-BEFORE", CollectedAt = t.AddMinutes(-1), ShopId = s.ShopA },
            new CustomerCollection { TenantId = tid, CustomerId = s.CustomerId, CollectedByUserId = s.Owner.UserId, Amount = 22m, UnappliedAmount = 22m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-AFTER", CollectedAt = t.AddMinutes(1), ShopId = s.ShopA });
        await db.SaveChangesAsync();

        Assert.Equal(11m, Line(await BookAsync(db, s, s.Manager, s.ShopA, day), "OldDuesNonCash"));
        Assert.Equal(22m, Line(await BookAsync(db, s, s.Manager, s.ShopA, day.AddDays(1)), "OldDuesNonCash"));

        // A day with no shifts closes with no counted cash; a day that has not started cannot close.
        db.ChangeTracker.Clear();
        var closed = await new CloseDayBook_Handler(db, s.Tenant, s.Manager, new NoAudit()).Handle(new CloseDayBook_Command { ShopId = s.ShopA, BusinessDate = day }, default);
        Assert.True(closed.IsSuccess, closed.Error);
        Assert.Null(closed.Data!.CountedCash);
        db.ChangeTracker.Clear();
        var future = await new CloseDayBook_Handler(db, s.Tenant, s.Manager, new NoAudit()).Handle(new CloseDayBook_Command { ShopId = s.ShopA, BusinessDate = Today.AddDays(1) }, default);
        Assert.Equal(DayBookErrors.Future, future.Code);
    }
}
