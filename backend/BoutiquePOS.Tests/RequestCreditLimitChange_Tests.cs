using BoutiquePOS.Application.Features.CustomerCredit.RequestCreditLimitChange;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BoutiquePOS.Tests;

public class RequestCreditLimitChange_Tests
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
        public int LogInTransactionCount { get; private set; }
        public AuditAction? LastAction { get; private set; }

        public Task LogAsync(AuditAction action, string entityType, string description,
            Guid? entityId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public void LogInTransaction(AuditAction action, string entityType, string description,
            Guid? entityId = null)
        {
            LogInTransactionCount++;
            LastAction = action;
        }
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
        var customer = new Customer
        {
            TenantId = tenantId,
            Name = "Test Customer",
            MobileNumber = "9" + Guid.NewGuid().ToString("N").Substring(0, 9),
            IsActive = true,
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private static RequestCreditLimitChange_Handler NewHandler(
        BoutiqueDbContext db, Guid tenantId, Guid userId, string role, TestAuditLog audit)
    {
        return new RequestCreditLimitChange_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = userId, Role = role },
            audit);
    }

    [Fact]
    public async Task Manager_Requests_New_Limit_Creates_Pending_Row_And_Audits()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var userId = Guid.NewGuid();
        var audit = new TestAuditLog();
        var handler = NewHandler(db, tenantId, userId, "StoreManager", audit);

        var result = await handler.Handle(new RequestCreditLimitChange_Command
        {
            CustomerId = customerId,
            RequestedAmount = 5000m,
            Notes = "First limit",
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(result.Data);
        Assert.Equal(customerId, result.Data!.CustomerId);
        Assert.Equal(5000m, result.Data.RequestedAmount);
        Assert.Equal("Pending", result.Data.State);

        var row = await db.CreditLimitApprovals
            .FirstAsync(a => a.Id == result.Data.Id && a.TenantId == tenantId);
        Assert.Equal(CreditLimitApprovalState.Pending, row.State);
        Assert.Equal(userId, row.RequestedByUserId);
        Assert.Null(row.ApprovedAt);
        Assert.Null(row.ApprovedAmount);
        Assert.NotNull(row.ExpiresAt);
        Assert.Equal(1, audit.LogInTransactionCount);
        Assert.Equal(AuditAction.CreditLimitRequested, audit.LastAction);
    }

    [Fact]
    public async Task Owner_Requests_New_Limit_Succeeds()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var handler = NewHandler(db, tenantId, Guid.NewGuid(), "BoutiqueOwner", new TestAuditLog());

        var result = await handler.Handle(new RequestCreditLimitChange_Command
        {
            CustomerId = customerId,
            RequestedAmount = 1000m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
    }

    [Fact]
    public async Task Cashier_Requests_Fails_With_Role_Error()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var handler = NewHandler(db, tenantId, Guid.NewGuid(), "Cashier", new TestAuditLog());

        var result = await handler.Handle(new RequestCreditLimitChange_Command
        {
            CustomerId = customerId,
            RequestedAmount = 1000m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("manager or owner", result.Error);
    }

    [Fact]
    public async Task Unknown_Customer_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var handler = NewHandler(db, tenantId, Guid.NewGuid(), "StoreManager", new TestAuditLog());

        var result = await handler.Handle(new RequestCreditLimitChange_Command
        {
            CustomerId = Guid.NewGuid(),
            RequestedAmount = 1000m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Customer not found", result.Error);
    }

    [Fact]
    public async Task Negative_Amount_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var handler = NewHandler(db, tenantId, Guid.NewGuid(), "StoreManager", new TestAuditLog());

        var result = await handler.Handle(new RequestCreditLimitChange_Command
        {
            CustomerId = customerId,
            RequestedAmount = -100m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("zero or greater", result.Error);
    }

    [Fact]
    public async Task Second_Pending_Request_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var handler = NewHandler(db, tenantId, Guid.NewGuid(), "StoreManager", new TestAuditLog());

        var first = await handler.Handle(new RequestCreditLimitChange_Command
        {
            CustomerId = customerId,
            RequestedAmount = 1000m,
        }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        var second = await handler.Handle(new RequestCreditLimitChange_Command
        {
            CustomerId = customerId,
            RequestedAmount = 2000m,
        }, CancellationToken.None);

        Assert.False(second.IsSuccess);
        Assert.Contains("pending credit-limit request", second.Error);
    }

    [Fact]
    public async Task ExpiresAt_Is_Seven_Days_After_RequestedAt()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var handler = NewHandler(db, tenantId, Guid.NewGuid(), "StoreManager", new TestAuditLog());

        var result = await handler.Handle(new RequestCreditLimitChange_Command
        {
            CustomerId = customerId,
            RequestedAmount = 500m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        var row = await db.CreditLimitApprovals
            .FirstAsync(a => a.Id == result.Data!.Id && a.TenantId == tenantId);
        var span = row.ExpiresAt!.Value - row.RequestedAt;
        Assert.Equal(7, (int)Math.Round(span.TotalDays));
    }

    [Fact]
    public async Task Zero_Amount_Is_Allowed()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var handler = NewHandler(db, tenantId, Guid.NewGuid(), "StoreManager", new TestAuditLog());

        var result = await handler.Handle(new RequestCreditLimitChange_Command
        {
            CustomerId = customerId,
            RequestedAmount = 0m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
    }
}