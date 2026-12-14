using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class StoreCreditService_Tests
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

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<Guid> SeedCustomer(BoutiqueDbContext db, Guid tenantId)
    {
        var c = new Customer
        {
            TenantId = tenantId, Name = "Test", MobileNumber = "9" + Guid.NewGuid().ToString("N").Substring(0, 9), IsActive = true,
        };
        db.Customers.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    [Fact]
    public async Task Issue_CreatesAccountAndLedgerRow()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var service = new StoreCreditService(db);
        var userId = Guid.NewGuid();

        await service.IssueAsync(tenantId, customerId, 500m, "RefundTransaction", Guid.NewGuid(), userId);
        await db.SaveChangesAsync();

        var account = await db.StoreCreditAccounts
            .FirstAsync(a => a.TenantId == tenantId && a.CustomerId == customerId);
        Assert.Equal(500m, account.CurrentBalance);

        var ledger = await db.StoreCreditLedgers
            .FirstAsync(l => l.TenantId == tenantId && l.CustomerId == customerId);
        Assert.Equal(500m, ledger.AmountDelta);
        Assert.Equal(500m, ledger.BalanceAfter);
        Assert.Equal("RefundTransaction", ledger.ReferenceType);

        var balance = await service.GetBalanceAsync(tenantId, customerId);
        Assert.Equal(500m, balance);
    }

    [Fact]
    public async Task Redeem_DecrementsAccountAndLedger()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var service = new StoreCreditService(db);
        var userId = Guid.NewGuid();

        await service.IssueAsync(tenantId, customerId, 1000m, "RefundTransaction", Guid.NewGuid(), userId);
        await db.SaveChangesAsync();

        await service.RedeemAsync(tenantId, customerId, 300m, "Redemption", Guid.NewGuid(), userId);
        await db.SaveChangesAsync();

        var account = await db.StoreCreditAccounts
            .FirstAsync(a => a.TenantId == tenantId && a.CustomerId == customerId);
        Assert.Equal(700m, account.CurrentBalance);

        var balance = await service.GetBalanceAsync(tenantId, customerId);
        Assert.Equal(700m, balance);
    }

    [Fact]
    public async Task Redeem_InsufficientBalance_Throws()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var service = new StoreCreditService(db);

        await service.IssueAsync(tenantId, customerId, 100m, "RefundTransaction", Guid.NewGuid(), Guid.NewGuid());
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RedeemAsync(tenantId, customerId, 500m, "Redemption", Guid.NewGuid(), Guid.NewGuid()));
        Assert.Contains("Insufficient store credit", ex.Message);
    }

    [Fact]
    public async Task Redeem_NoAccount_Throws()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var service = new StoreCreditService(db);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RedeemAsync(tenantId, customerId, 100m, "Redemption", Guid.NewGuid(), Guid.NewGuid()));
        Assert.Contains("Insufficient store credit", ex.Message);
    }

    [Fact]
    public async Task Issue_ZeroOrNegative_Throws()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var service = new StoreCreditService(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.IssueAsync(tenantId, customerId, 0m, "RefundTransaction", Guid.NewGuid(), Guid.NewGuid()));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.IssueAsync(tenantId, customerId, -50m, "RefundTransaction", Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public async Task GetBalance_NoMovements_ReturnsZero()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var service = new StoreCreditService(db);

        var balance = await service.GetBalanceAsync(tenantId, customerId);
        Assert.Equal(0m, balance);
    }

    [Fact]
    public async Task MultipleIssues_AccumulateCorrectly()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var service = new StoreCreditService(db);
        var userId = Guid.NewGuid();

        await service.IssueAsync(tenantId, customerId, 100m, "RefundTransaction", Guid.NewGuid(), userId);
        await db.SaveChangesAsync();
        await service.IssueAsync(tenantId, customerId, 250m, "RefundTransaction", Guid.NewGuid(), userId);
        await db.SaveChangesAsync();

        var balance = await service.GetBalanceAsync(tenantId, customerId);
        Assert.Equal(350m, balance);

        var account = await db.StoreCreditAccounts
            .FirstAsync(a => a.TenantId == tenantId && a.CustomerId == customerId);
        Assert.Equal(350m, account.CurrentBalance);
    }
}