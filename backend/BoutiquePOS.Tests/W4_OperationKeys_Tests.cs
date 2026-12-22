using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.DayBook;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W4 slice 8 (UX-05; contract: lost response -> "Check status" by operation ID, never a false success or a double
// posting). The W4 postings take an Idempotency-Key: the same key and request returns the first result and posts
// nothing again; the same key with another request is refused; the claim is recorded in posted_operations, which the
// operation status screen reads. SYNTHETIC data only.
public class W4_OperationKeys_Tests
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

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static DateOnly Today => BusinessDayResolver.GetBusinessDate(DateTime.UtcNow, new ShopConfiguration());

    private static async Task<(TenantContext Tenant, As Owner, Guid Shop)> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
        var shop = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "C1", Name = "Synthetic main shop" };
        db.LegalEntities.Add(entity);
        db.Shops.Add(shop);
        await db.SaveChangesAsync();
        return (tenant, owner, shop.Id);
    }

    [PostgreSqlC1Fact]
    public async Task An_expense_sent_twice_with_one_key_is_recorded_once()
    {
        var options = Options();
        var (tenant, owner, shop) = await SeedAsync(options, "w4-8-expense");
        await using var db = new BoutiqueDbContext(options, tenant);
        RecordExpense_Command Expense(decimal amount) => new()
        {
            ShopId = shop, Category = "Courier", Amount = amount, PaymentMode = PaymentMode.UPI, Reference = "UPI-SYN-K1", OperationKey = "w4-8-exp-1",
        };

        db.ChangeTracker.Clear();
        var first = await new RecordExpense_Handler(db, tenant, owner, new NoAudit()).Handle(Expense(60m), default);
        Assert.True(first.IsSuccess, first.Error);
        db.ChangeTracker.Clear();
        var again = await new RecordExpense_Handler(db, tenant, owner, new NoAudit()).Handle(Expense(60m), default);
        Assert.True(again.IsSuccess, again.Error);
        Assert.Equal(first.Data!.ExpenseId, again.Data!.ExpenseId);
        db.ChangeTracker.Clear();
        var other = await new RecordExpense_Handler(db, tenant, owner, new NoAudit()).Handle(Expense(70m), default);
        Assert.Equal(OperationClaim.KeyConflict, other.Code);

        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Expenses.CountAsync(e => e.ShopId == shop));
        Assert.True(await db.PostedOperations.AnyAsync(o => o.OperationKey == "w4-8-exp-1" && o.OperationType == OperationJournal.Expense && o.ResponseJson != ""));
    }

    [PostgreSqlC1Fact]
    public async Task A_day_close_sent_twice_with_one_key_makes_one_version()
    {
        var options = Options();
        var (tenant, owner, shop) = await SeedAsync(options, "w4-8-close");
        await using var db = new BoutiqueDbContext(options, tenant);
        CloseDayBook_Command Close(string key) => new() { ShopId = shop, BusinessDate = Today, OperationKey = key };

        db.ChangeTracker.Clear();
        var first = await new CloseDayBook_Handler(db, tenant, owner, new NoAudit()).Handle(Close("w4-8-close-1"), default);
        Assert.True(first.IsSuccess, first.Error);
        db.ChangeTracker.Clear();
        var again = await new CloseDayBook_Handler(db, tenant, owner, new NoAudit()).Handle(Close("w4-8-close-1"), default);
        Assert.True(again.IsSuccess, again.Error);                   // the first result, not "already closed"
        Assert.Equal(1, Assert.Single(again.Data!.Closes).Version);
        db.ChangeTracker.Clear();
        var newKey = await new CloseDayBook_Handler(db, tenant, owner, new NoAudit()).Handle(Close("w4-8-close-2"), default);
        Assert.Equal(DayBookErrors.NoteRequired, newKey.Code);       // a new key is a new request
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.DayBookCloses.CountAsync(c => c.ShopId == shop));
    }

    [PostgreSqlC1Fact]
    public async Task A_payment_check_sent_twice_with_one_key_is_kept_once()
    {
        var options = Options();
        var (tenant, owner, shop) = await SeedAsync(options, "w4-8-tender");
        await using var db = new BoutiqueDbContext(options, tenant);
        var sale = new Sale { TenantId = tenant.TenantId, CashierUserId = owner.UserId, ShopId = shop, SubTotal = 300m, TaxableTotal = 300m, GrandTotal = 300m };
        var payment = new Payment { TenantId = tenant.TenantId, SaleId = sale.Id, TotalAmount = 300m };
        var split = new PaymentSplit { TenantId = tenant.TenantId, PaymentId = payment.Id, PaymentMode = PaymentMode.UPI, Amount = 300m, ReferenceNumber = "UPI-SYN-K3" };
        db.Sales.Add(sale);
        db.Payments.Add(payment);
        db.PaymentSplits.Add(split);
        await db.SaveChangesAsync();

        CheckTender_Command Check() => new()
        {
            SourceType = TenderSources.SaleTender, SourceId = split.Id, State = "Matched", SettlementReference = "STMT-SYN-K3", OperationKey = "w4-8-tender-1",
        };
        db.ChangeTracker.Clear();
        Assert.True((await new CheckTender_Handler(db, tenant, owner, new NoAudit()).Handle(Check(), default)).IsSuccess);
        db.ChangeTracker.Clear();
        var again = await new CheckTender_Handler(db, tenant, owner, new NoAudit()).Handle(Check(), default);
        Assert.True(again.IsSuccess, again.Error);                   // the first result, not "already Matched"
        Assert.Equal("Matched", again.Data!.State);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.TenderChecks.CountAsync(t => t.SourceId == split.Id));
    }
}
