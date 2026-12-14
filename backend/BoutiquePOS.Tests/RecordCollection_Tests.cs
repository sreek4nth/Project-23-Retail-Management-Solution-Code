using BoutiquePOS.Application.Features.Collections.RecordCollection;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class RecordCollection_Tests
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
        public string Role { get; set; } = "StoreManager";
    }

    private class TestAuditLog : IAuditLogService
    {
        public int LogCount { get; private set; }
        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null) => LogCount++;
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static RecordCollection_Handler NewHandler(BoutiqueDbContext db, Guid tenantId, TestAuditLog audit)
    {
        var user = new TestUserContext { UserId = Guid.NewGuid() };
        TestShifts.EnsureOpenAsync(db, tenantId, user.UserId).GetAwaiter().GetResult(); // C4 P0-6
        return new RecordCollection_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            user,
            audit);
    }

    private static async Task<Guid> SeedCustomer(BoutiqueDbContext db, Guid tenantId)
    {
        var c = new Customer
        {
            TenantId = tenantId,
            Name = "Test Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N").Substring(0, 9),
            IsActive = true,
        };
        db.Customers.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    private static async Task<Guid> SeedDebit(BoutiqueDbContext db, Guid tenantId, Guid customerId, decimal amount, DateTime? postedAt = null)
    {
        var row = new CustomerLedger
        {
            TenantId = tenantId,
            CustomerId = customerId,
            AmountDelta = amount,
            BalanceAfter = 0m,
            State = CustomerLedgerState.Posted,
            ReferenceType = "Sale",
            ReferenceId = Guid.NewGuid(),
            PostedAt = postedAt ?? DateTime.UtcNow,
            CreatedByUserId = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
        };
        db.CustomerLedgers.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    [Fact]
    public async Task Collection_ExactAmount_ClearsOneDebit()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedDebit(db, tenantId, customerId, 500m);
        var audit = new TestAuditLog();
        var handler = NewHandler(db, tenantId, audit);

        var result = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customerId,
            Amount = 500m,
            PaymentMode = PaymentMode.Cash,
            IdempotencyKey = Guid.NewGuid(),
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(500m, result.Data!.AppliedAmount);
        Assert.Equal(0m, result.Data.UnappliedAmount);
        Assert.Equal(1, result.Data.AllocationsCreated);
        Assert.Equal(0m, result.Data.CurrentExposure);
        Assert.Equal(1, audit.LogCount);
    }

    [Fact]
    public async Task Collection_PartialAmount_LeavesRemainingExposure()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedDebit(db, tenantId, customerId, 1000m);
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var result = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customerId,
            Amount = 300m,
            PaymentMode = PaymentMode.UPI,
            ReferenceNumber = "UPI123",
            IdempotencyKey = Guid.NewGuid(),
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(300m, result.Data!.AppliedAmount);
        Assert.Equal(0m, result.Data.UnappliedAmount);
        Assert.Equal(700m, result.Data.CurrentExposure);
    }

    [Fact]
    public async Task Collection_Overpayment_HasUnappliedAmount()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedDebit(db, tenantId, customerId, 200m);
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var result = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customerId,
            Amount = 500m,
            PaymentMode = PaymentMode.Cash,
            IdempotencyKey = Guid.NewGuid(),
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(200m, result.Data!.AppliedAmount);
        Assert.Equal(300m, result.Data.UnappliedAmount);
        Assert.Equal(-300m, result.Data.CurrentExposure);  // customer is in credit
    }

    [Fact]
    public async Task Collection_FIFO_AppliesToOldestDebitFirst()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var olderId = await SeedDebit(db, tenantId, customerId, 100m, DateTime.UtcNow.AddDays(-10));
        var newerId = await SeedDebit(db, tenantId, customerId, 100m, DateTime.UtcNow.AddDays(-1));
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var result = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customerId,
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
            IdempotencyKey = Guid.NewGuid(),
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        var allocations = await db.CustomerCollectionAllocations
            .Where(a => a.CustomerCollectionId == result.Data!.CollectionId)
            .ToListAsync();
        Assert.Single(allocations);
        Assert.Equal(olderId, allocations[0].CustomerLedgerId);
        Assert.Equal(100m, allocations[0].AppliedAmount);
    }

    [Fact]
    public async Task Collection_NoOutstanding_CreatesFullUnapplied()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var result = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customerId,
            Amount = 300m,
            PaymentMode = PaymentMode.Cash,
            IdempotencyKey = Guid.NewGuid(),
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(0m, result.Data!.AppliedAmount);
        Assert.Equal(300m, result.Data.UnappliedAmount);
        Assert.Equal(-300m, result.Data.CurrentExposure);
    }

    [Fact]
    public async Task Collection_UnknownCustomer_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var result = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = Guid.NewGuid(),
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Customer not found", result.Error);
    }

    [Fact]
    public async Task Collection_StoreCreditTender_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var result = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customerId,
            Amount = 100m,
            PaymentMode = PaymentMode.StoreCredit,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("not a collection tender", result.Error);
    }

    [Fact]
    public async Task Collection_Idempotent_SameKeyReturnsExisting()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedDebit(db, tenantId, customerId, 500m);
        var key = Guid.NewGuid();
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var first = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customerId,
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
            IdempotencyKey = key,
        }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        var second = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customerId,
            Amount = 100m,
            PaymentMode = PaymentMode.Cash,
            IdempotencyKey = key,
        }, CancellationToken.None);
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Data!.CollectionId, second.Data!.CollectionId);
        Assert.Equal(0, second.Data.AllocationsCreated);  // no new allocations
    }

    [Fact]
    public async Task Collection_ZeroAmount_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var handler = NewHandler(db, tenantId, new TestAuditLog());

        var result = await handler.Handle(new RecordCollection_Command
        {
            CustomerId = customerId,
            Amount = 0m,
            PaymentMode = PaymentMode.Cash,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
    }
}