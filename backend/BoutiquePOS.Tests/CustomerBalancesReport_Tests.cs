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

public class CustomerBalancesReport_Tests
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

    private static BoutiqueDbContext NewDb(Guid tid)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(ConnectionString).Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tid });
    }

    private static async Task<(Guid userId, Guid customerId)> Seed(BoutiqueDbContext db, Guid tid)
    {
        var user = new User
        {
            TenantId = tid, Email = "c-" + Guid.NewGuid().ToString("N") + "@example.com",
            PasswordHash = "x", FullName = "Manager", Role = UserRole.Cashier,
            IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var cust = new BoutiquePOS.Domain.Entities.Customer.Customer
        {
            TenantId = tid, Name = "Test Customer", MobileNumber = "0987654321", IsActive = true,
        };
        db.Customers.Add(cust);
        await db.SaveChangesAsync();
        return (user.Id, cust.Id);
    }

    private static void AddLedger(BoutiqueDbContext db, Guid tid, Guid user, Guid cust,
        decimal delta, DateTime at, CustomerLedgerState state = CustomerLedgerState.Posted)
        => db.CustomerLedgers.Add(new CustomerLedger
        {
            TenantId = tid, CustomerId = cust, State = state, AmountDelta = delta,
            ReferenceType = "Test", PostedAt = at, CreatedByUserId = user,
        });

    private static Task<BoutiquePOS.Application.Common.Result<CustomerBalancesReportResponse>> Run(
        BoutiqueDbContext db, Guid tid)
        => new GetCustomerBalancesReport_Handler(db, new TestTenantContext { TenantId = tid })
            .Handle(new GetCustomerBalancesReport_Query(), CancellationToken.None);

    [Fact]
    public async Task GoldenDay_OpeningFiftyMinusCollectionThirty_IsTwenty()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var (user, cust) = await Seed(db, tid);
        AddLedger(db, tid, user, cust, 50m, DateTime.UtcNow.AddHours(-2));
        AddLedger(db, tid, user, cust, -30m, DateTime.UtcNow.AddHours(-1));
        await db.SaveChangesAsync();

        var r = await Run(db, tid);

        var row = Assert.Single(r.Data!.Rows);
        Assert.Equal(20m, row.PostedBalance);
        Assert.Equal(20m, r.Data.TotalPostedBalance);
        Assert.Equal("0987654321", row.MobileNumber);
    }

    [Fact]
    public async Task Pending_IsShownSeparately_NotInPostedBalance()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var (user, cust) = await Seed(db, tid);
        AddLedger(db, tid, user, cust, 50m, DateTime.UtcNow.AddHours(-2));
        AddLedger(db, tid, user, cust, 70m, DateTime.UtcNow.AddHours(-1), CustomerLedgerState.AuthorizedPending);
        await db.SaveChangesAsync();

        var row = Assert.Single((await Run(db, tid)).Data!.Rows);

        Assert.Equal(50m, row.PostedBalance);
        Assert.Equal(70m, row.PendingAuthorized);
    }

    private static async Task<Guid> AddCharge(BoutiqueDbContext db, Guid tid, Guid user, Guid cust, decimal amt, int daysAgo, string refType = "Sale")
    {
        var l = new CustomerLedger { TenantId = tid, CustomerId = cust, State = CustomerLedgerState.Posted, AmountDelta = amt, ReferenceType = refType, PostedAt = DateTime.UtcNow.AddDays(-daysAgo), CreatedByUserId = user };
        db.CustomerLedgers.Add(l);
        await db.SaveChangesAsync();
        return l.Id;
    }

    private static async Task AddAllocation(BoutiqueDbContext db, Guid tid, Guid ledgerId, decimal applied, DateTime? reversedAt = null)
    {
        var col = new CustomerCollection { TenantId = tid, CustomerId = db.CustomerLedgers.Single(x => x.Id == ledgerId).CustomerId, Amount = applied, AppliedAmount = applied, UnappliedAmount = 0m, CollectedAt = DateTime.UtcNow, CollectedByUserId = Guid.NewGuid(), IdempotencyKey = Guid.NewGuid() };
        db.CustomerCollections.Add(col);
        await db.SaveChangesAsync();
        db.CustomerCollectionAllocations.Add(new CustomerCollectionAllocation { TenantId = tid, CustomerCollectionId = col.Id, CustomerLedgerId = ledgerId, AppliedAmount = applied, ReversedAt = reversedAt });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Ageing_FollowsRecordedAllocations()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var (user, cust) = await Seed(db, tid);
        var old = await AddCharge(db, tid, user, cust, 100m, 40);
        var recent = await AddCharge(db, tid, user, cust, 50m, 5);
        await AddAllocation(db, tid, old, 100m);
        await AddAllocation(db, tid, recent, 20m);
        await AddCharge(db, tid, user, cust, -120m, 1, "Collection");

        var row = Assert.Single((await Run(db, tid)).Data!.Rows);

        Assert.Equal(30m, row.PostedBalance);
        Assert.Equal(0m, row.Age31To60);
        Assert.Equal(30m, row.Age0To30);
        Assert.Equal(0m, row.UnagedBalance);
    }

    [Fact]
    public async Task ReversedCollection_ReopensDebtAtItsOriginalAge()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var (user, cust) = await Seed(db, tid);
        var old = await AddCharge(db, tid, user, cust, 100m, 40);
        await AddAllocation(db, tid, old, 100m, DateTime.UtcNow);
        await AddCharge(db, tid, user, cust, -100m, 2, "Collection");
        await AddCharge(db, tid, user, cust, 100m, 0, "CollectionReversal");

        var row = Assert.Single((await Run(db, tid)).Data!.Rows);

        Assert.Equal(100m, row.PostedBalance);
        Assert.Equal(100m, row.Age31To60);
        Assert.Equal(0m, row.Age0To30);
    }

    [Fact]
    public async Task OverLimit_IsFlagged_WhenExposureExceedsApprovedLimit()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var (user, cust) = await Seed(db, tid);
        AddLedger(db, tid, user, cust, 150m, DateTime.UtcNow.AddDays(-2));
        db.CreditLimitApprovals.Add(new CreditLimitApproval
        {
            TenantId = tid, CustomerId = cust, RequestedAmount = 100m, ApprovedAmount = 100m,
            State = CreditLimitApprovalState.Approved, RequestedByUserId = user,
            ApprovedByUserId = user, ApprovedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var row = Assert.Single((await Run(db, tid)).Data!.Rows);

        Assert.True(row.OverLimit);
        Assert.Equal(100m, row.ApprovedLimit);
    }
}
