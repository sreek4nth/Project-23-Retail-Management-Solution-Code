// C4 final run (09 Dec 2026) — G-01 customer opening due (maintainer decision
// "APPROVED FOR IMPLEMENTATION"). Handler-level PostgreSQL tests; each test runs
// in its own tenant inside a transaction that is rolled back.

using BoutiquePOS.Application.Features.Collections.RecordCollection;
using BoutiquePOS.Application.Features.CustomerOpeningBalance;
using BoutiquePOS.Application.Features.Reports.CustomerBalances;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class CustomerOpeningBalance_Tests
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
        public string Role { get; set; } = "BoutiqueOwner";
    }

    private class TestAuditLog : IAuditLogService
    {
        public List<AuditAction> Actions { get; } = new();
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null) => Actions.Add(action);
    }

    private sealed record Ctx(BoutiqueDbContext Db, Guid TenantId, Guid OwnerId, Guid ManagerId,
        string ManagerEmail, Guid CustomerId, TestAuditLog Audit)
    {
        public TestTenantContext Tenant => new() { TenantId = TenantId };
        public TestUserContext Owner => new() { UserId = OwnerId, Role = "BoutiqueOwner" };
    }

    private static async Task<Ctx> Seed(BoutiqueDbContext db, Guid tenantId)
    {
        var hasher = new PasswordHasher();
        var owner = new User
        {
            TenantId = tenantId, Email = $"owner-{Guid.NewGuid():N}@ob.example", PasswordHash = "x",
            FullName = "OB Owner", Role = UserRole.BoutiqueOwner, IsActive = true,
        };
        var manager = new User
        {
            TenantId = tenantId, Email = $"manager-{Guid.NewGuid():N}@ob.example", PasswordHash = "x",
            FullName = "OB Manager", Role = UserRole.StoreManager, IsActive = true,
            PinHash = hasher.Hash("2468"), PinSetAt = DateTime.UtcNow,
        };
        var customer = new Customer
        {
            TenantId = tenantId, Name = "OB Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true,
        };
        db.Users.AddRange(owner, manager);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return new Ctx(db, tenantId, owner.Id, manager.Id, manager.Email, customer.Id, new TestAuditLog());
    }

    private static BoutiqueDbContext NewDb(Guid tenantId) =>
        new(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(ConnectionString).Options,
            new TestTenantContext { TenantId = tenantId });

    private static Task<BoutiquePOS.Application.Common.Result<CustomerOpeningBalanceEntry>> Post(
        Ctx c, decimal amount, string role = "BoutiqueOwner") =>
        new PostCustomerOpeningBalance_Handler(c.Db, c.Tenant, new TestUserContext { UserId = c.OwnerId, Role = role }, c.Audit)
            .Handle(new PostCustomerOpeningBalance_Command
            {
                CustomerId = c.CustomerId, Amount = amount, AsOfDate = new DateOnly(2026, 11, 30),
                Reference = "OLD-LEDGER-7", Reason = "Carried over from paper ledger",
            }, CancellationToken.None);

    private static Task<BoutiquePOS.Application.Common.Result<CustomerOpeningBalanceEntry>> Reverse(
        Ctx c, Guid ledgerId, string pin = "2468", string? email = null) =>
        new ReverseCustomerOpeningBalance_Handler(c.Db, c.Tenant, c.Owner, new PasswordHasher(), c.Audit)
            .Handle(new ReverseCustomerOpeningBalance_Command
            {
                CustomerId = c.CustomerId, LedgerId = ledgerId, ManagerEmail = email ?? c.ManagerEmail,
                Pin = pin, Reason = "Wrong amount entered",
            }, CancellationToken.None);

    private static Task<decimal> Exposure(Ctx c) =>
        c.Db.CustomerLedgers.IgnoreQueryFilters()
            .Where(l => l.TenantId == c.TenantId && l.CustomerId == c.CustomerId && l.State == CustomerLedgerState.Posted)
            .SumAsync(l => l.AmountDelta);

    [Fact]
    public async Task Post_WritesOneReceivableRow_AndNothingElse()
    {
        var tid = Guid.NewGuid();
        await using var db = NewDb(tid);
        await using var tx = await db.Database.BeginTransactionAsync();
        var c = await Seed(db, tid);

        var r = await Post(c, 50m);
        Assert.True(r.IsSuccess, r.Error);

        var row = await db.CustomerLedgers.IgnoreQueryFilters().SingleAsync(l => l.TenantId == tid);
        Assert.Equal("OpeningBalance", row.ReferenceType);
        Assert.Equal(50m, row.AmountDelta);
        Assert.Equal(CustomerLedgerState.Posted, row.State);
        Assert.Equal(new DateTime(2026, 11, 30), row.PostedAt.Date);       // balance-as-of date
        Assert.Equal(c.OwnerId, row.CreatedByUserId);                     // source / authorization
        Assert.Contains("OLD-LEDGER-7", row.Notes);
        Assert.Contains("Carried over from paper ledger", row.Notes);
        Assert.Equal(new[] { AuditAction.CustomerOpeningBalancePosted }, c.Audit.Actions);
        Assert.Equal(50m, await Exposure(c));

        // Not a sale, tax, payment, shift or cash movement.
        Assert.False(await db.Sales.IgnoreQueryFilters().AnyAsync(s => s.TenantId == tid));
        Assert.False(await db.PaymentSplits.IgnoreQueryFilters().AnyAsync(p => p.TenantId == tid));
        Assert.False(await db.CashMovements.IgnoreQueryFilters().AnyAsync(m => m.TenantId == tid));
        Assert.False(await db.CustomerCollections.IgnoreQueryFilters().AnyAsync(x => x.TenantId == tid));

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task SecondActiveOpeningDue_IsRefused_ButAllowedAfterReversal()
    {
        var tid = Guid.NewGuid();
        await using var db = NewDb(tid);
        await using var tx = await db.Database.BeginTransactionAsync();
        var c = await Seed(db, tid);

        var first = await Post(c, 50m);
        Assert.True(first.IsSuccess, first.Error);

        var dup = await Post(c, 50m);
        Assert.False(dup.IsSuccess);
        Assert.Equal("opening_balance_exists", dup.Code);
        Assert.Equal(50m, await Exposure(c));

        var rev = await Reverse(c, first.Data!.LedgerId);
        Assert.True(rev.IsSuccess, rev.Error);
        Assert.Equal(0m, await Exposure(c));

        var corrected = await Post(c, 45m);                              // correction = reverse + re-post
        Assert.True(corrected.IsSuccess, corrected.Error);
        Assert.Equal(45m, await Exposure(c));

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Reverse_NeedsValidManagerPin_WritesCompensatingRow_TokenAndAudit_OnlyOnce()
    {
        var tid = Guid.NewGuid();
        await using var db = NewDb(tid);
        await using var tx = await db.Database.BeginTransactionAsync();
        var c = await Seed(db, tid);
        var posted = await Post(c, 50m);
        var id = posted.Data!.LedgerId;

        var wrongPin = await Reverse(c, id, pin: "0000");
        Assert.False(wrongPin.IsSuccess);
        Assert.Equal("Invalid PIN.", wrongPin.Error);

        var notManager = await Reverse(c, id, email: "nobody@ob.example");
        Assert.False(notManager.IsSuccess);
        Assert.Equal(50m, await Exposure(c));

        var ok = await Reverse(c, id);
        Assert.True(ok.IsSuccess, ok.Error);

        var original = await db.CustomerLedgers.IgnoreQueryFilters().SingleAsync(l => l.Id == id);
        Assert.Equal(50m, original.AmountDelta);                          // never edited
        var comp = await db.CustomerLedgers.IgnoreQueryFilters()
            .SingleAsync(l => l.TenantId == tid && l.ReferenceType == "OpeningBalanceReversal");
        Assert.Equal(-50m, comp.AmountDelta);
        Assert.Equal(id, comp.ReferenceId);
        Assert.Contains("Wrong amount entered", comp.Notes);

        var token = await db.ApprovalTokens.IgnoreQueryFilters()
            .SingleAsync(t => t.TenantId == tid && t.ReferenceEntityId == id);
        Assert.Equal(ApprovalPurpose.Reversal, token.Purpose);
        Assert.Equal(c.ManagerId, token.ManagerUserId);
        Assert.NotNull(token.ConsumedAt);
        Assert.Contains(AuditAction.CustomerOpeningBalanceReversed, c.Audit.Actions);

        var again = await Reverse(c, id);
        Assert.False(again.IsSuccess);
        Assert.Equal(0m, await Exposure(c));

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Reverse_IsRefused_WhileCollectionsAreAppliedToIt()
    {
        var tid = Guid.NewGuid();
        await using var db = NewDb(tid);
        await using var tx = await db.Database.BeginTransactionAsync();
        var c = await Seed(db, tid);
        var posted = await Post(c, 50m);

        var collect = await new RecordCollection_Handler(db, c.Tenant, c.Owner, c.Audit)
            .Handle(new RecordCollection_Command { CustomerId = c.CustomerId, Amount = 30m, PaymentMode = PaymentMode.UPI },
                CancellationToken.None);
        Assert.True(collect.IsSuccess, collect.Error);

        var rev = await Reverse(c, posted.Data!.LedgerId);
        Assert.False(rev.IsSuccess);
        Assert.Equal("opening_balance_has_collections", rev.Code);
        Assert.Equal(20m, await Exposure(c));

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task CollectionAfterReversal_DoesNotAllocateToTheReversedOpeningDue()
    {
        var tid = Guid.NewGuid();
        await using var db = NewDb(tid);
        await using var tx = await db.Database.BeginTransactionAsync();
        var c = await Seed(db, tid);
        var posted = await Post(c, 50m);
        Assert.True((await Reverse(c, posted.Data!.LedgerId)).IsSuccess);

        var collect = await new RecordCollection_Handler(db, c.Tenant, c.Owner, c.Audit)
            .Handle(new RecordCollection_Command { CustomerId = c.CustomerId, Amount = 10m, PaymentMode = PaymentMode.UPI },
                CancellationToken.None);
        Assert.True(collect.IsSuccess, collect.Error);
        Assert.Equal(0m, collect.Data!.AppliedAmount);                    // nothing owed -> unapplied credit
        Assert.Equal(10m, collect.Data.UnappliedAmount);
        Assert.False(await db.CustomerCollectionAllocations.IgnoreQueryFilters()
            .AnyAsync(a => a.TenantId == tid && a.CustomerLedgerId == posted.Data.LedgerId));

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task CustomerBalancesReport_ShowsOpeningDueAsUnaged()
    {
        var tid = Guid.NewGuid();
        await using var db = NewDb(tid);
        await using var tx = await db.Database.BeginTransactionAsync();
        var c = await Seed(db, tid);
        Assert.True((await Post(c, 50m)).IsSuccess);

        var report = await new GetCustomerBalancesReport_Handler(db, c.Tenant)
            .Handle(new GetCustomerBalancesReport_Query(), CancellationToken.None);
        Assert.True(report.IsSuccess, report.Error);
        var row = Assert.Single(report.Data!.Rows);
        Assert.Equal(50m, row.PostedBalance);
        Assert.Equal(50m, row.UnagedBalance);
        Assert.Equal(0m, row.Age0To30 + row.Age31To60 + row.Age61To90 + row.Age90Plus);

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Cashier_IsRefused_ByTheHandler_Too()
    {
        var tid = Guid.NewGuid();
        await using var db = NewDb(tid);
        await using var tx = await db.Database.BeginTransactionAsync();
        var c = await Seed(db, tid);

        var r = await Post(c, 50m, role: "Cashier");
        Assert.False(r.IsSuccess);
        Assert.False(await db.CustomerLedgers.IgnoreQueryFilters().AnyAsync(l => l.TenantId == tid));

        await tx.RollbackAsync();
    }
}
