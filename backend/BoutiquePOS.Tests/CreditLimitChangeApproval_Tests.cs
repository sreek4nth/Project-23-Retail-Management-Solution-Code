using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.CustomerCredit.ApproveCreditLimitChange;
using BoutiquePOS.Application.Features.CustomerCredit.IssueCreditLimitChangeToken;
using BoutiquePOS.Application.Features.CustomerCredit.RequestCreditLimitChange;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class CreditLimitChangeApproval_Tests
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

    private static IPasswordHasher NewHasher() => new PasswordHasher();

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

    private static async Task<(Guid managerId, string managerEmail, string pin)> SeedManager(
        BoutiqueDbContext db, Guid tenantId, UserRole role = UserRole.StoreManager)
    {
        var hasher = NewHasher();
        var pin = "1234";
        var manager = new User
        {
            TenantId = tenantId,
            Email = $"mgr-{Guid.NewGuid():N}@test.local",
            FullName = "Test Manager",
            PasswordHash = hasher.Hash("password"),
            PinHash = hasher.Hash(pin),
            Role = role,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(manager);
        await db.SaveChangesAsync();
        return (manager.Id, manager.Email, pin);
    }

    private static async Task<Guid> SeedPendingApproval(
        BoutiqueDbContext db, Guid tenantId, Guid customerId, Guid requesterId,
        decimal requestedAmount = 5000m)
    {
        var approval = new CreditLimitApproval
        {
            TenantId = tenantId,
            CustomerId = customerId,
            RequestedAmount = requestedAmount,
            State = CreditLimitApprovalState.Pending,
            RequestedAt = DateTime.UtcNow,
            RequestedByUserId = requesterId,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            CreatedAt = DateTime.UtcNow,
        };
        db.CreditLimitApprovals.Add(approval);
        await db.SaveChangesAsync();
        return approval.Id;
    }

    // ============================================================
    // IssueCreditLimitChangeToken tests
    // ============================================================

    [Fact]
    public async Task IssueToken_HappyPath_CreatesTokenWithHash()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (managerId, managerEmail, pin) = await SeedManager(db, tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var requesterId = Guid.NewGuid();
        var approvalId = await SeedPendingApproval(db, tenantId, customerId, requesterId);

        var handler = new IssueCreditLimitChangeToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = Guid.NewGuid() }, NewHasher());

        var result = await handler.Handle(new IssueCreditLimitChangeToken_Command
        {
            ManagerEmail = managerEmail,
            Pin = pin,
            CreditLimitApprovalId = approvalId,
            ApprovedAmount = 5000m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotEqual(Guid.Empty, result.Data!.ApprovalTokenId);

        var token = await db.ApprovalTokens
            .FirstAsync(t => t.Id == result.Data.ApprovalTokenId && t.TenantId == tenantId);
        Assert.Equal(ApprovalPurpose.CreditLimitChange, token.Purpose);
        Assert.Equal("CreditLimitApproval", token.ReferenceEntityType);
        Assert.Equal(approvalId, token.ReferenceEntityId);
        Assert.Equal(managerId, token.ManagerUserId);
        Assert.Null(token.ConsumedAt);
        Assert.NotNull(token.ApprovedPayloadHash);
        Assert.True(token.ExpiresAt > DateTime.UtcNow.AddSeconds(45));
    }

    [Fact]
    public async Task IssueToken_SelfApproval_Blocked()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (managerId, managerEmail, pin) = await SeedManager(db, tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var approvalId = await SeedPendingApproval(db, tenantId, customerId, requesterId: managerId);

        var handler = new IssueCreditLimitChangeToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = managerId }, NewHasher());

        var result = await handler.Handle(new IssueCreditLimitChangeToken_Command
        {
            ManagerEmail = managerEmail,
            Pin = pin,
            CreditLimitApprovalId = approvalId,
            ApprovedAmount = 5000m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("cannot approve your own", result.Error);
    }

    [Fact]
    public async Task IssueToken_WrongPin_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (_, managerEmail, _) = await SeedManager(db, tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var approvalId = await SeedPendingApproval(db, tenantId, customerId, Guid.NewGuid());

        var handler = new IssueCreditLimitChangeToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = Guid.NewGuid() }, NewHasher());

        var result = await handler.Handle(new IssueCreditLimitChangeToken_Command
        {
            ManagerEmail = managerEmail,
            Pin = "9999",
            CreditLimitApprovalId = approvalId,
            ApprovedAmount = 5000m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Invalid PIN", result.Error);
    }

    [Fact]
    public async Task IssueToken_NonManagerRole_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (_, email, pin) = await SeedManager(db, tenantId, UserRole.Cashier);
        var customerId = await SeedCustomer(db, tenantId);
        var approvalId = await SeedPendingApproval(db, tenantId, customerId, Guid.NewGuid());

        var handler = new IssueCreditLimitChangeToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = Guid.NewGuid() }, NewHasher());

        var result = await handler.Handle(new IssueCreditLimitChangeToken_Command
        {
            ManagerEmail = email,
            Pin = pin,
            CreditLimitApprovalId = approvalId,
            ApprovedAmount = 5000m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Only managers and owners", result.Error);
    }

    [Fact]
    public async Task IssueToken_NonPendingApproval_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (_, email, pin) = await SeedManager(db, tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var approvalId = await SeedPendingApproval(db, tenantId, customerId, Guid.NewGuid());

        var approval = await db.CreditLimitApprovals.FirstAsync(a => a.Id == approvalId);
        approval.State = CreditLimitApprovalState.Rejected;
        await db.SaveChangesAsync();

        var handler = new IssueCreditLimitChangeToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = Guid.NewGuid() }, NewHasher());

        var result = await handler.Handle(new IssueCreditLimitChangeToken_Command
        {
            ManagerEmail = email,
            Pin = pin,
            CreditLimitApprovalId = approvalId,
            ApprovedAmount = 5000m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("only Pending", result.Error);
    }

    // ============================================================
    // ApproveCreditLimitChange tests
    // ============================================================

    private static async Task<(Guid approvalId, Guid tokenId, decimal approvedAmount)>
        SetupPendingWithToken(BoutiqueDbContext db, Guid tenantId)
    {
        var (_, email, pin) = await SeedManager(db, tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var requesterId = Guid.NewGuid();
        var approvalId = await SeedPendingApproval(db, tenantId, customerId, requesterId, 5000m);

        var issueHandler = new IssueCreditLimitChangeToken_Handler(
            db, new TestTenantContext { TenantId = tenantId }, new TestUserContext { UserId = Guid.NewGuid() }, NewHasher());
        var issueResult = await issueHandler.Handle(new IssueCreditLimitChangeToken_Command
        {
            ManagerEmail = email,
            Pin = pin,
            CreditLimitApprovalId = approvalId,
            ApprovedAmount = 5000m,
        }, CancellationToken.None);
        Assert.True(issueResult.IsSuccess, issueResult.Error);

        return (approvalId, issueResult.Data!.ApprovalTokenId, 5000m);
    }

    [Fact]
    public async Task Approve_HappyPath_TransitionsToApproved_ConsumesToken()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (approvalId, tokenId, amount) = await SetupPendingWithToken(db, tenantId);

        var handler = new ApproveCreditLimitChange_Handler(
            db, new TestUserContext { UserId = Guid.NewGuid() });

        var result = await handler.Handle(new ApproveCreditLimitChange_Command
        {
            CreditLimitApprovalId = approvalId,
            ApprovalTokenId = tokenId,
            ApprovedAmount = amount,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("Approved", result.Data!.State);
        Assert.Equal(amount, result.Data.ApprovedAmount);

        var approval = await db.CreditLimitApprovals.FirstAsync(a => a.Id == approvalId);
        Assert.Equal(CreditLimitApprovalState.Approved, approval.State);
        Assert.Equal(amount, approval.ApprovedAmount);
        Assert.NotNull(approval.ApprovedAt);
        Assert.Equal(tokenId, approval.ApprovalTokenId);
        Assert.Null(approval.ExpiresAt);

        var token = await db.ApprovalTokens.FirstAsync(t => t.Id == tokenId);
        Assert.NotNull(token.ConsumedAt);
    }

    [Fact]
    public async Task Approve_WrongApprovedAmount_HashMismatch_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (approvalId, tokenId, _) = await SetupPendingWithToken(db, tenantId);

        var handler = new ApproveCreditLimitChange_Handler(
            db, new TestUserContext { UserId = Guid.NewGuid() });

        var result = await handler.Handle(new ApproveCreditLimitChange_Command
        {
            CreditLimitApprovalId = approvalId,
            ApprovalTokenId = tokenId,
            ApprovedAmount = 9999m,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("does not match", result.Error);
    }

    [Fact]
    public async Task Approve_AlreadyConsumedToken_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (approvalId, tokenId, amount) = await SetupPendingWithToken(db, tenantId);

        var handler = new ApproveCreditLimitChange_Handler(
            db, new TestUserContext { UserId = Guid.NewGuid() });

        var first = await handler.Handle(new ApproveCreditLimitChange_Command
        {
            CreditLimitApprovalId = approvalId,
            ApprovalTokenId = tokenId,
            ApprovedAmount = amount,
        }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        var second = await handler.Handle(new ApproveCreditLimitChange_Command
        {
            CreditLimitApprovalId = approvalId,
            ApprovalTokenId = tokenId,
            ApprovedAmount = amount,
        }, CancellationToken.None);

        Assert.False(second.IsSuccess);
        Assert.Contains("already been used", second.Error);
    }

    [Fact]
    public async Task Approve_ExpiredToken_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (approvalId, tokenId, amount) = await SetupPendingWithToken(db, tenantId);

        var token = await db.ApprovalTokens.FirstAsync(t => t.Id == tokenId);
        token.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();

        var handler = new ApproveCreditLimitChange_Handler(
            db, new TestUserContext { UserId = Guid.NewGuid() });

        var result = await handler.Handle(new ApproveCreditLimitChange_Command
        {
            CreditLimitApprovalId = approvalId,
            ApprovalTokenId = tokenId,
            ApprovedAmount = amount,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("expired", result.Error);
    }

    [Fact]
    public async Task Approve_WrongReferenceEntity_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (approvalId, tokenId, amount) = await SetupPendingWithToken(db, tenantId);

        var handler = new ApproveCreditLimitChange_Handler(
            db, new TestUserContext { UserId = Guid.NewGuid() });

        var result = await handler.Handle(new ApproveCreditLimitChange_Command
        {
            CreditLimitApprovalId = Guid.NewGuid(),
            ApprovalTokenId = tokenId,
            ApprovedAmount = amount,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("does not match", result.Error);
    }

    [Fact]
    public async Task Approve_WrongPurpose_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var (approvalId, tokenId, amount) = await SetupPendingWithToken(db, tenantId);

        var token = await db.ApprovalTokens.FirstAsync(t => t.Id == tokenId);
        token.Purpose = ApprovalPurpose.BillDiscrepancy;
        await db.SaveChangesAsync();

        var handler = new ApproveCreditLimitChange_Handler(
            db, new TestUserContext { UserId = Guid.NewGuid() });

        var result = await handler.Handle(new ApproveCreditLimitChange_Command
        {
            CreditLimitApprovalId = approvalId,
            ApprovalTokenId = tokenId,
            ApprovedAmount = amount,
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("wrong purpose", result.Error);
    }
}