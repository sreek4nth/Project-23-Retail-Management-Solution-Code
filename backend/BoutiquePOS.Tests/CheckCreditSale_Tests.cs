using BoutiquePOS.Application.Features.CreditSales.CheckCreditSale;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class CheckCreditSale_Tests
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

    private static async Task SeedApprovedLimit(BoutiqueDbContext db, Guid tenantId, Guid customerId, decimal amount)
    {
        var now = DateTime.UtcNow;
        db.CreditLimitApprovals.Add(new CreditLimitApproval
        {
            TenantId = tenantId,
            CustomerId = customerId,
            RequestedAmount = amount,
            ApprovedAmount = amount,
            State = CreditLimitApprovalState.Approved,
            RequestedAt = now,
            RequestedByUserId = Guid.NewGuid(),
            ApprovedAt = now,
            ApprovedByUserId = Guid.NewGuid(),
            CreatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    private static async Task SeedLedgerDebit(BoutiqueDbContext db, Guid tenantId, Guid customerId, decimal amount)
    {
        db.CustomerLedgers.Add(new CustomerLedger
        {
            TenantId = tenantId,
            CustomerId = customerId,
            AmountDelta = amount,
            BalanceAfter = amount,
            State = CustomerLedgerState.Posted,
            ReferenceType = "Sale",
            ReferenceId = Guid.NewGuid(),
            PostedAt = DateTime.UtcNow,
            CreatedByUserId = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<Guid> SeedExceptionToken(
        BoutiqueDbContext db, Guid tenantId, Guid customerId,
        DateTime? expiresAt = null, DateTime? consumedAt = null,
        ApprovalPurpose purpose = ApprovalPurpose.CreditLimitException)
    {
        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId = tenantId,
            CashierUserId = Guid.NewGuid(),
            ManagerUserId = Guid.NewGuid(),
            Purpose = purpose,
            ReferenceEntityType = "Customer",
            ReferenceEntityId = customerId,
            IssuedAt = now,
            ExpiresAt = expiresAt ?? now.AddSeconds(60),
            ConsumedAt = consumedAt,
            ApprovedPayloadHash = "test-hash",
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();
        return token.Id;
    }

    [Fact]
    public async Task NotCreditEnabled_Blocked()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);

        var handler = new CheckCreditSale_Handler(db);
        var result = await handler.Handle(new CheckCreditSale_Query
        {
            CustomerId = customerId,
            CreditPortion = 500m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Data!.Allowed);
        Assert.False(result.Data.CreditEnabled);
        Assert.Contains("approved credit limit", result.Data.Reason);
    }

    [Fact]
    public async Task WithinLimit_Allowed()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedApprovedLimit(db, tenantId, customerId, 5000m);
        await SeedLedgerDebit(db, tenantId, customerId, 1000m);

        var handler = new CheckCreditSale_Handler(db);
        var result = await handler.Handle(new CheckCreditSale_Query
        {
            CustomerId = customerId,
            CreditPortion = 2000m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Data!.Allowed);
        Assert.True(result.Data.CreditEnabled);
        Assert.Equal(5000m, result.Data.ApprovedLimit);
        Assert.Equal(1000m, result.Data.CurrentExposure);
        Assert.Equal(4000m, result.Data.AvailableCredit);
    }

    [Fact]
    public async Task OverLimit_NoToken_Blocked()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedApprovedLimit(db, tenantId, customerId, 5000m);
        await SeedLedgerDebit(db, tenantId, customerId, 4000m);

        var handler = new CheckCreditSale_Handler(db);
        var result = await handler.Handle(new CheckCreditSale_Query
        {
            CustomerId = customerId,
            CreditPortion = 2000m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Data!.Allowed);
        Assert.Contains("would be exceeded", result.Data.Reason);
    }

    [Fact]
    public async Task OverLimit_ValidToken_Allowed()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedApprovedLimit(db, tenantId, customerId, 5000m);
        await SeedLedgerDebit(db, tenantId, customerId, 4000m);
        var tokenId = await SeedExceptionToken(db, tenantId, customerId);

        var handler = new CheckCreditSale_Handler(db);
        var result = await handler.Handle(new CheckCreditSale_Query
        {
            CustomerId = customerId,
            CreditPortion = 2000m,
            CreditApprovalTokenId = tokenId,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Data!.Allowed);
        Assert.Contains("valid CreditLimitException token", result.Data.Reason);
    }

    [Fact]
    public async Task OverLimit_ExpiredToken_Blocked()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedApprovedLimit(db, tenantId, customerId, 5000m);
        await SeedLedgerDebit(db, tenantId, customerId, 4000m);
        var tokenId = await SeedExceptionToken(db, tenantId, customerId,
            expiresAt: DateTime.UtcNow.AddSeconds(-1));

        var handler = new CheckCreditSale_Handler(db);
        var result = await handler.Handle(new CheckCreditSale_Query
        {
            CustomerId = customerId,
            CreditPortion = 2000m,
            CreditApprovalTokenId = tokenId,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Data!.Allowed);
        Assert.Contains("missing, expired, wrong purpose, or already consumed", result.Data.Reason);
    }

    [Fact]
    public async Task OverLimit_WrongPurposeToken_Blocked()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedApprovedLimit(db, tenantId, customerId, 5000m);
        await SeedLedgerDebit(db, tenantId, customerId, 4000m);
        var tokenId = await SeedExceptionToken(db, tenantId, customerId,
            purpose: ApprovalPurpose.CreditLimitChange);

        var handler = new CheckCreditSale_Handler(db);
        var result = await handler.Handle(new CheckCreditSale_Query
        {
            CustomerId = customerId,
            CreditPortion = 2000m,
            CreditApprovalTokenId = tokenId,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Data!.Allowed);
    }

    [Fact]
    public async Task ZeroCreditPortion_Allowed()
    {
        var tenantId = Guid.NewGuid();
        await using var db = NewDb(tenantId);
        var customerId = await SeedCustomer(db, tenantId);
        await SeedApprovedLimit(db, tenantId, customerId, 5000m);

        var handler = new CheckCreditSale_Handler(db);
        var result = await handler.Handle(new CheckCreditSale_Query
        {
            CustomerId = customerId,
            CreditPortion = 0m,
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Data!.Allowed);
    }
}