using BoutiquePOS.Application.Features.Billing.Drafts;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class DraftMarkPostedVerificationTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private static (BoutiqueDbContext Db, TenantContext Tenant, TestUserContext User) Setup(Guid tenantId, Guid userId)
    {
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var tenant = new TenantContext();
        tenant.SetTenant(tenantId, "test");
        var user = new TestUserContext { UserId = userId };
        return (new BoutiqueDbContext(options, tenant), tenant, user);
    }

    [Fact]
    public async Task MarkPosted_RejectsUnknownSaleId()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var (db, tenant, user) = Setup(tenantId, userId);

        var draft = new SaleDraft
        {
            TenantId = tenantId,
            CashierUserId = userId,
            DraftPayloadJson = "{}",
            ReferenceNote = "Test draft",
            Revision = 1,
            LastModifiedAt = DateTime.UtcNow
        };
        db.SaleDrafts.Add(draft);
        await db.SaveChangesAsync();

        var handler = new MarkDraftPosted_Handler(db, tenant, user);
        var result = await handler.Handle(
            new MarkDraftPosted_Command { DraftId = draft.Id, SaleId = Guid.NewGuid() },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("not valid", result.Error);
    }

    [Fact]
    public async Task MarkPosted_RejectsSaleBelongingToDifferentCashier()
    {
        var tenantId = Guid.NewGuid();
        var ownerUserId = Guid.NewGuid();
        var otherCashierId = Guid.NewGuid();

        var (db, tenant, ownerUser) = Setup(tenantId, ownerUserId);

        var draft = new SaleDraft
        {
            TenantId = tenantId,
            CashierUserId = ownerUserId,
            DraftPayloadJson = "{}",
            ReferenceNote = "Test draft",
            Revision = 1,
            LastModifiedAt = DateTime.UtcNow
        };
        db.SaleDrafts.Add(draft);

        var foreignSale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = otherCashierId,
            SubTotal = 100, TaxableTotal = 100, GstTotal = 5, GrandTotal = 105
        };
        db.Sales.Add(foreignSale);
        await db.SaveChangesAsync();

        var handler = new MarkDraftPosted_Handler(db, tenant, ownerUser);
        var result = await handler.Handle(
            new MarkDraftPosted_Command { DraftId = draft.Id, SaleId = foreignSale.Id },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("not valid", result.Error);
    }

    [Fact]
    public async Task MarkPosted_AcceptsSaleBelongingToSameCashier()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var (db, tenant, user) = Setup(tenantId, userId);

        var draft = new SaleDraft
        {
            TenantId = tenantId,
            CashierUserId = userId,
            DraftPayloadJson = "{}",
            ReferenceNote = "Test draft",
            Revision = 1,
            LastModifiedAt = DateTime.UtcNow
        };
        db.SaleDrafts.Add(draft);

        var ownSale = new Sale
        {
            TenantId = tenantId,
            CashierUserId = userId,
            SubTotal = 100, TaxableTotal = 100, GstTotal = 5, GrandTotal = 105
        };
        db.Sales.Add(ownSale);
        await db.SaveChangesAsync();

        var handler = new MarkDraftPosted_Handler(db, tenant, user);
        var result = await handler.Handle(
            new MarkDraftPosted_Command { DraftId = draft.Id, SaleId = ownSale.Id },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var reloaded = await db.SaleDrafts.IgnoreQueryFilters().FirstAsync(d => d.Id == draft.Id);
        Assert.Equal(ownSale.Id, reloaded.SaleId);
        Assert.NotNull(reloaded.PostedAt);
    }
}