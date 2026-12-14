using BoutiquePOS.Application.Features.Collections.ReverseCollection;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class CollectionReversal_Tests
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

    private static async Task<Guid> SeedCollection(BoutiqueDbContext db, Guid tenantId, Guid customerId, decimal amount)
    {
        var now = DateTime.UtcNow;
        var col = new CustomerCollection
        {
            TenantId = tenantId,
            CustomerId = customerId,
            Amount = amount,
            AppliedAmount = amount,
            UnappliedAmount = 0m,
            PaymentMode = PaymentMode.Cash,
            CollectedAt = now,
            CollectedByUserId = Guid.NewGuid(),
            CreatedAt = now,
        };
        db.CustomerCollections.Add(col);

        db.CustomerLedgers.Add(new CustomerLedger
        {
            TenantId = tenantId,
            CustomerId = customerId,
            AmountDelta = -amount,
            BalanceAfter = 0m,
            State = CustomerLedgerState.Posted,
            ReferenceType = "Collection",
            ReferenceId = col.Id,
            PostedAt = now,
            CreatedByUserId = Guid.NewGuid(),
            CreatedAt = now,
        });
        await db.SaveChangesAsync();
        return col.Id;
    }

    private static async Task<Guid> IssueToken(BoutiqueDbContext db, Guid tenantId, Guid collectionId, Guid cashierId)
    {
        var col = await db.CustomerCollections.FirstAsync(c => c.Id == collectionId);
        var hash = BoutiquePOS.Application.Common.Billing.ApprovalPayloadHasher
            .ComputeCollectionReversalHash(col.Id, col.Amount);
        var token = new ApprovalToken
        {
            TenantId = tenantId,
            CashierUserId = cashierId,
            ManagerUserId = Guid.NewGuid(),
            Purpose = ApprovalPurpose.CollectionReversal,
            ReferenceEntityType = "CustomerCollection",
            ReferenceEntityId = collectionId,
            IssuedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = hash,
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();
        return token.Id;
    }

    [Fact]
    public async Task Reverse_HappyPath_CompensatingRowWritten()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var colId = await SeedCollection(db, tenantId, customerId, 300m);
        var tokenId = await IssueToken(db, tenantId, colId, Guid.NewGuid());
        var audit = new TestAuditLog();

        var handler = new ReverseCollection_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = Guid.NewGuid() },
            audit);

        var result = await handler.Handle(new ReverseCollection_Command
        {
            CustomerCollectionId = colId,
            ApprovalTokenId = tokenId,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(300m, result.Data!.ReversedAmount);
        Assert.Equal(0m, result.Data.CurrentExposure);

        var col = await db.CustomerCollections.FirstAsync(c => c.Id == colId);
        Assert.NotNull(col.ReversedAt);
        Assert.NotNull(col.ReversedByUserId);
        Assert.Equal(tokenId, col.ReversalApprovalTokenId);

        var reversalRow = await db.CustomerLedgers
            .FirstAsync(l => l.ReferenceType == "CollectionReversal" && l.ReferenceId == colId);
        Assert.Equal(300m, reversalRow.AmountDelta);

        var token = await db.ApprovalTokens.FirstAsync(t => t.Id == tokenId);
        Assert.NotNull(token.ConsumedAt);

        Assert.Equal(1, audit.LogCount);
    }

    [Fact]
    public async Task Reverse_AlreadyReversed_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var colId = await SeedCollection(db, tenantId, customerId, 300m);
        var token1 = await IssueToken(db, tenantId, colId, Guid.NewGuid());

        var handler = new ReverseCollection_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = Guid.NewGuid() },
            new TestAuditLog());

        var first = await handler.Handle(new ReverseCollection_Command { CustomerCollectionId = colId, ApprovalTokenId = token1 }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        // Issue token2 AFTER token1 consumed (partial unique index allows only one
        // unconsumed token per reference entity - ADR 003 Section 16, ADR 004 6.4).
        var token2 = await IssueToken(db, tenantId, colId, Guid.NewGuid());

        var second = await handler.Handle(new ReverseCollection_Command { CustomerCollectionId = colId, ApprovalTokenId = token2 }, CancellationToken.None);
        Assert.False(second.IsSuccess);
        Assert.Contains("already been reversed", second.Error);
    }

    [Fact]
    public async Task Reverse_ExpiredToken_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var colId = await SeedCollection(db, tenantId, customerId, 100m);
        var tokenId = await IssueToken(db, tenantId, colId, Guid.NewGuid());

        var token = await db.ApprovalTokens.FirstAsync(t => t.Id == tokenId);
        token.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();

        var handler = new ReverseCollection_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = Guid.NewGuid() },
            new TestAuditLog());

        var result = await handler.Handle(new ReverseCollection_Command { CustomerCollectionId = colId, ApprovalTokenId = tokenId }, CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Contains("expired", result.Error);
    }

    [Fact]
    public async Task Reverse_WrongPurpose_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var colId = await SeedCollection(db, tenantId, customerId, 100m);
        var tokenId = await IssueToken(db, tenantId, colId, Guid.NewGuid());

        var token = await db.ApprovalTokens.FirstAsync(t => t.Id == tokenId);
        token.Purpose = ApprovalPurpose.CreditLimitChange;
        await db.SaveChangesAsync();

        var handler = new ReverseCollection_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = Guid.NewGuid() },
            new TestAuditLog());

        var result = await handler.Handle(new ReverseCollection_Command { CustomerCollectionId = colId, ApprovalTokenId = tokenId }, CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Contains("wrong purpose", result.Error);
    }

    [Fact]
    public async Task Reverse_HashMismatch_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var colId = await SeedCollection(db, tenantId, customerId, 100m);
        var tokenId = await IssueToken(db, tenantId, colId, Guid.NewGuid());

        var col = await db.CustomerCollections.FirstAsync(c => c.Id == colId);
        col.Amount = 999m;
        await db.SaveChangesAsync();

        var handler = new ReverseCollection_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = Guid.NewGuid() },
            new TestAuditLog());

        var result = await handler.Handle(new ReverseCollection_Command { CustomerCollectionId = colId, ApprovalTokenId = tokenId }, CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Contains("changed since approval", result.Error);
    }

    [Fact]
    public async Task Reverse_WrongReference_Fails()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        var colId = await SeedCollection(db, tenantId, customerId, 100m);
        var tokenId = await IssueToken(db, tenantId, colId, Guid.NewGuid());

        var handler = new ReverseCollection_Handler(
            db,
            new TestTenantContext { TenantId = tenantId },
            new TestUserContext { UserId = Guid.NewGuid() },
            new TestAuditLog());

        var result = await handler.Handle(new ReverseCollection_Command
        {
            CustomerCollectionId = Guid.NewGuid(),
            ApprovalTokenId = tokenId,
        }, CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Contains("does not match", result.Error);
    }
}