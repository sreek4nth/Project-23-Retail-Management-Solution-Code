using BoutiquePOS.Application.Features.CustomerCredit.GetCreditLimit;
using BoutiquePOS.Application.Features.CustomerCredit.GetPendingCreditLimits;
using BoutiquePOS.Application.Features.CustomerCredit.RejectCreditLimitChange;
using BoutiquePOS.Application.Features.CustomerCredit.SweepExpiredCreditLimitRequests;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class CreditLimitLifecycle_Tests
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
        { LogInTransactionCount++; LastAction = action; }
    }

    private static BoutiqueDbContext NewDb(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tenantId });
    }

    private static async Task<Guid> SeedCustomer(BoutiqueDbContext db, Guid tenantId, string name = "Test Customer")
    {
        var customer = new Customer
        {
            TenantId = tenantId,
            Name = name,
            MobileNumber = "9" + Guid.NewGuid().ToString("N").Substring(0, 9),
            IsActive = true,
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private static async Task<Guid> SeedApproval(
        BoutiqueDbContext db, Guid tenantId, Guid customerId,
        CreditLimitApprovalState state, decimal requestedAmount = 5000m,
        decimal? approvedAmount = null, DateTime? requestedAt = null,
        DateTime? expiresAt = null)
    {
        var now = DateTime.UtcNow;
        var approval = new CreditLimitApproval
        {
            TenantId = tenantId,
            CustomerId = customerId,
            RequestedAmount = requestedAmount,
            State = state,
            RequestedAt = requestedAt ?? now,
            RequestedByUserId = Guid.NewGuid(),
            ApprovedAmount = approvedAmount,
            ApprovedAt = state == CreditLimitApprovalState.Approved ? now : null,
            ApprovedByUserId = state == CreditLimitApprovalState.Approved ? Guid.NewGuid() : null,
            ExpiresAt = expiresAt ?? (state == CreditLimitApprovalState.Pending ? now.AddDays(7) : null),
            CreatedAt = now,
        };
        db.CreditLimitApprovals.Add(approval);
        await db.SaveChangesAsync();
        return approval.Id;
    }

    // ---------- Reject ----------

    [Fact]
    public async Task Reject_HappyPath_TransitionsToRejected()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var approvalId = await SeedApproval(db, tenantId, customerId, CreditLimitApprovalState.Pending);
        var audit = new TestAuditLog();

        var handler = new RejectCreditLimitChange_Handler(
            db, new TestUserContext { Role = "StoreManager" }, audit);

        var result = await handler.Handle(new RejectCreditLimitChange_Command
        {
            CreditLimitApprovalId = approvalId,
            Reason = "Insufficient documentation",
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("Rejected", result.Data!.State);

        var row = await db.CreditLimitApprovals.FirstAsync(a => a.Id == approvalId);
        Assert.Equal(CreditLimitApprovalState.Rejected, row.State);
        Assert.Equal("Insufficient documentation", row.RejectionReason);
        Assert.Null(row.ApprovedAmount);
        Assert.Null(row.ApprovedAt);
        Assert.Equal(1, audit.LogInTransactionCount);
        Assert.Equal(AuditAction.CreditLimitRejected, audit.LastAction);
    }

    [Fact]
    public async Task Reject_NonPending_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var approvalId = await SeedApproval(db, tenantId, customerId,
            CreditLimitApprovalState.Approved, approvedAmount: 5000m);

        var handler = new RejectCreditLimitChange_Handler(
            db, new TestUserContext { Role = "StoreManager" }, new TestAuditLog());

        var result = await handler.Handle(new RejectCreditLimitChange_Command
        {
            CreditLimitApprovalId = approvalId,
            Reason = "Late",
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("only Pending", result.Error);
    }

    [Fact]
    public async Task Reject_CashierRole_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var approvalId = await SeedApproval(db, tenantId, customerId, CreditLimitApprovalState.Pending);

        var handler = new RejectCreditLimitChange_Handler(
            db, new TestUserContext { Role = "Cashier" }, new TestAuditLog());

        var result = await handler.Handle(new RejectCreditLimitChange_Command
        {
            CreditLimitApprovalId = approvalId,
            Reason = "Nope",
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("manager or owner", result.Error);
    }

    // ---------- Sweep ----------

    [Fact]
    public async Task Sweep_ExpiresDuePending_LeavesOthersAlone()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerA = await SeedCustomer(db, tenantId, "A");
        var customerB = await SeedCustomer(db, tenantId, "B");
        var customerC = await SeedCustomer(db, tenantId, "C");
        var customerD = await SeedCustomer(db, tenantId, "D");

        var dueId = await SeedApproval(db, tenantId, customerA,
            CreditLimitApprovalState.Pending, expiresAt: DateTime.UtcNow.AddDays(-1));
        var notDueId = await SeedApproval(db, tenantId, customerB,
            CreditLimitApprovalState.Pending, expiresAt: DateTime.UtcNow.AddDays(3));
        var alreadyApprovedId = await SeedApproval(db, tenantId, customerC,
            CreditLimitApprovalState.Approved, approvedAmount: 1000m);
        var alreadyRejectedId = await SeedApproval(db, tenantId, customerD,
            CreditLimitApprovalState.Rejected);

        var audit = new TestAuditLog();
        var handler = new SweepExpiredCreditLimitRequests_Handler(db, audit);
        var result = await handler.Handle(new SweepExpiredCreditLimitRequests_Command(), CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(1, result.Data!.ExpiredCount);

        var states = await db.CreditLimitApprovals
            .Where(a => a.Id == dueId || a.Id == notDueId || a.Id == alreadyApprovedId || a.Id == alreadyRejectedId)
            .ToDictionaryAsync(a => a.Id, a => a.State);

        Assert.Equal(CreditLimitApprovalState.Expired, states[dueId]);
        Assert.Equal(CreditLimitApprovalState.Pending, states[notDueId]);
        Assert.Equal(CreditLimitApprovalState.Approved, states[alreadyApprovedId]);
        Assert.Equal(CreditLimitApprovalState.Rejected, states[alreadyRejectedId]);
        Assert.Equal(1, audit.LogInTransactionCount);
        Assert.Equal(AuditAction.CreditLimitExpired, audit.LastAction);
    }

    [Fact]
    public async Task Sweep_NothingDue_NoChanges()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedApproval(db, tenantId, customerId,
            CreditLimitApprovalState.Pending, expiresAt: DateTime.UtcNow.AddDays(5));

        var handler = new SweepExpiredCreditLimitRequests_Handler(db, new TestAuditLog());
        var result = await handler.Handle(new SweepExpiredCreditLimitRequests_Command(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Data!.ExpiredCount);
    }

    // ---------- GetCreditLimit ----------

    [Fact]
    public async Task Get_ReturnsLatestApprovedAndFullHistory()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);

        await SeedApproval(db, tenantId, customerId, CreditLimitApprovalState.Rejected);
        await SeedApproval(db, tenantId, customerId, CreditLimitApprovalState.Approved,
            approvedAmount: 3000m, requestedAt: DateTime.UtcNow.AddDays(-10));
        await SeedApproval(db, tenantId, customerId, CreditLimitApprovalState.Approved,
            approvedAmount: 5000m, requestedAt: DateTime.UtcNow.AddDays(-1));

        var handler = new GetCreditLimit_Handler(db);
        var result = await handler.Handle(new GetCreditLimit_Query { CustomerId = customerId }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(5000m, result.Data!.CurrentApprovedLimit);
        Assert.Equal(3, result.Data.History.Count);
    }

    [Fact]
    public async Task Get_UnknownCustomer_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);

        var handler = new GetCreditLimit_Handler(db);
        var result = await handler.Handle(new GetCreditLimit_Query { CustomerId = Guid.NewGuid() }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Customer not found", result.Error);
    }

    [Fact]
    public async Task Get_NoApprovals_ReturnsNullLimitAndEmptyHistory()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);

        var handler = new GetCreditLimit_Handler(db);
        var result = await handler.Handle(new GetCreditLimit_Query { CustomerId = customerId }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Data!.CurrentApprovedLimit);
        Assert.Empty(result.Data.History);
    }

    // ---------- GetPendingCreditLimits ----------

    [Fact]
    public async Task GetPending_ReturnsOnlyPending_WithCustomerName()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var aliceId = await SeedCustomer(db, tenantId, "Alice");
        var bobId = await SeedCustomer(db, tenantId, "Bob");

        await SeedApproval(db, tenantId, aliceId, CreditLimitApprovalState.Pending);
        await SeedApproval(db, tenantId, bobId, CreditLimitApprovalState.Approved, approvedAmount: 1000m);

        var handler = new GetPendingCreditLimits_Handler(db);
        var result = await handler.Handle(new GetPendingCreditLimits_Query(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Data!);
        Assert.Equal(aliceId, result.Data[0].CustomerId);
        Assert.Equal("Alice", result.Data[0].CustomerName);
    }
}