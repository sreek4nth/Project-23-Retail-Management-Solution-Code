using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Collections.GetOpenDues;
using BoutiquePOS.Application.Features.Collections.RecordCollection;
using BoutiquePOS.Application.Features.Collections.ReverseCollection;
using BoutiquePOS.Application.Features.CustomerOpeningBalance;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W4 slice 2 (NR-16; checks W4-02, W4-06 part; inherited gap G-20). Customer receivables per entity:
//   - G-20: a reversed collection puts the due back on its original row; the reversal row itself is not a
//     new due, so a later receipt cannot be spread onto it;
//   - a receipt can pay dues chosen on the screen (else oldest first); paying more than is open on a due, or
//     more in total than was received, or a due of another entity, is refused and nothing is saved;
//   - a UPI/card reference is used for one collection only; a collection is reversed once;
//   - one opening due per customer per legal entity.
// Overpayment policy (DEC-07a) is not decided: as in C4, money not put against a due is kept unapplied,
// never spread. SYNTHETIC entities, shops, customer and amounts only.
public class W4_Receivables_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid EntityA, Guid EntityB, Guid ShopA, Guid ShopB, Guid CustomerId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var a = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
        var b = new LegalEntity { TenantId = tid, Name = "Synthetic Paints B Traders" };
        var shopA = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "C1", Name = "Synthetic main shop" };
        var shopB = new Shop { TenantId = tid, LegalEntityId = b.Id, Code = "C2", Name = "Synthetic second shop" };
        db.LegalEntities.AddRange(a, b);
        db.Shops.AddRange(shopA, shopB);
        var customer = new Customer { TenantId = tid, Name = "Synthetic painter", MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, a.Id, b.Id, shopA.Id, shopB.Id, customer.Id);
    }

    private static async Task<Guid> DueAsync(BoutiqueDbContext db, Seeded s, decimal amount, Guid shopId, int daysAgo)
    {
        var row = new CustomerLedger
        {
            TenantId = s.Tenant.TenantId, CustomerId = s.CustomerId, AmountDelta = amount, State = CustomerLedgerState.Posted,
            ReferenceType = "Sale", ReferenceId = Guid.NewGuid(), ShopId = shopId, PostedAt = DateTime.UtcNow.AddDays(-daysAgo), CreatedByUserId = s.Owner.UserId,
        };
        db.CustomerLedgers.Add(row);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return row.Id;
    }

    private static RecordCollection_Handler Collect(BoutiqueDbContext db, Seeded s) => new(db, s.Tenant, s.Owner, new NoAudit());

    private static async Task<Result<ReverseCollection_Response>> ReverseAsync(BoutiqueDbContext db, Seeded s, Guid collectionId)
    {
        var col = await db.CustomerCollections.AsNoTracking().FirstAsync(c => c.Id == collectionId);
        var token = new ApprovalToken
        {
            TenantId = s.Tenant.TenantId, CashierUserId = s.Owner.UserId, ManagerUserId = Guid.NewGuid(),
            Purpose = ApprovalPurpose.CollectionReversal, ReferenceEntityType = "CustomerCollection", ReferenceEntityId = collectionId,
            IssuedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddSeconds(60),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeCollectionReversalHash(col.Id, col.Amount),
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var r = await new ReverseCollection_Handler(db, s.Tenant, s.Owner, new NoAudit())
            .Handle(new ReverseCollection_Command { CustomerCollectionId = collectionId, ApprovalTokenId = token.Id }, default);
        db.ChangeTracker.Clear();
        return r;
    }

    [PostgreSqlC1Fact]
    public async Task G20_a_reversed_collection_is_not_a_new_due()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-ar-g20");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var due = await DueAsync(db, s, 1000m, s.ShopA, 5);

        var first = await Collect(db, s).Handle(new RecordCollection_Command
            { CustomerId = s.CustomerId, Amount = 600m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-G20-1", IdempotencyKey = Guid.NewGuid(), ShopId = s.ShopA }, default);
        Assert.True(first.IsSuccess, first.Error);
        db.ChangeTracker.Clear();
        var reversed = await ReverseAsync(db, s, first.Data!.CollectionId);
        Assert.True(reversed.IsSuccess, reversed.Error);
        var again = await ReverseAsync(db, s, first.Data.CollectionId);
        Assert.False(again.IsSuccess);   // reversed once only
        Assert.Contains("already been reversed", again.Error);

        // 1,000 is owed again. A receipt of 1,600 pays the original 1,000; 600 stays unapplied.
        var second = await Collect(db, s).Handle(new RecordCollection_Command
            { CustomerId = s.CustomerId, Amount = 1600m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-G20-2", IdempotencyKey = Guid.NewGuid(), ShopId = s.ShopA }, default);
        Assert.True(second.IsSuccess, second.Error);
        Assert.Equal((1000m, 600m, 1), (second.Data!.AppliedAmount, second.Data.UnappliedAmount, second.Data.AllocationsCreated));
        db.ChangeTracker.Clear();
        var target = await db.CustomerCollectionAllocations.AsNoTracking().Where(x => x.CustomerCollectionId == second.Data.CollectionId).Select(x => x.CustomerLedgerId).SingleAsync();
        Assert.Equal(due, target);
        var reversalRow = await db.CustomerLedgers.AsNoTracking().SingleAsync(l => l.CustomerId == s.CustomerId && l.ReferenceType == "CollectionReversal");
        Assert.Equal(s.EntityA, reversalRow.LegalEntityId);   // the reversal stays in the collection's books
        Assert.Empty((await new GetOpenDues_Handler(db, s.Tenant).Handle(new GetOpenDues_Query { CustomerId = s.CustomerId }, default)).Data!);
    }

    [PostgreSqlC1Fact]
    public async Task A_receipt_pays_the_chosen_dues_and_refuses_too_much_or_another_entity()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-ar-choose");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var older = await DueAsync(db, s, 500m, s.ShopA, 40);
        var newer = await DueAsync(db, s, 300m, s.ShopA, 3);
        var otherEntity = await DueAsync(db, s, 200m, s.ShopB, 10);

        var open = (await new GetOpenDues_Handler(db, s.Tenant).Handle(new GetOpenDues_Query { CustomerId = s.CustomerId }, default)).Data!;
        Assert.Equal(new[] { older, otherEntity, newer }, open.Select(o => o.CustomerLedgerId).ToArray());   // oldest first
        Assert.Equal(s.EntityB, open.Single(o => o.CustomerLedgerId == otherEntity).LegalEntityId);

        Assert.Equal(CollectionErrors.OverAllocation, await RefusedUpi(db, s, 400m, (newer, 400m)));          // more than open on the due
        Assert.Equal(CollectionErrors.OverAllocation, await RefusedUpi(db, s, 300m, (older, 200m), (newer, 200m)));   // more than received
        Assert.Equal(CollectionErrors.BadAllocation, await RefusedUpi(db, s, 200m, (otherEntity, 200m)));    // another entity's due
        Assert.Equal(CollectionErrors.BadAllocation, await RefusedUpi(db, s, 100m, (newer, 50m), (newer, 50m)));    // chosen twice
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.CustomerCollections.AsNoTracking().CountAsync(c => c.CustomerId == s.CustomerId));

        var paid = await Collect(db, s).Handle(new RecordCollection_Command
        {
            CustomerId = s.CustomerId, Amount = 350m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-CHOOSE", IdempotencyKey = Guid.NewGuid(), ShopId = s.ShopA,
            Allocations = new() { new CollectionAllocationInput { CustomerLedgerId = newer, Amount = 300m } },
        }, default);
        Assert.True(paid.IsSuccess, paid.Error);
        Assert.Equal((300m, 50m), (paid.Data!.AppliedAmount, paid.Data.UnappliedAmount));   // the rest is kept unapplied, not spread
        db.ChangeTracker.Clear();
        open = (await new GetOpenDues_Handler(db, s.Tenant).Handle(new GetOpenDues_Query { CustomerId = s.CustomerId }, default)).Data!;
        Assert.Equal(new[] { (older, 500m), (otherEntity, 200m) }, open.Select(o => (o.CustomerLedgerId, o.Open)).ToArray());
    }

    private static async Task<string?> RefusedUpi(BoutiqueDbContext db, Seeded s, decimal amount, params (Guid Id, decimal Amount)[] picks)
    {
        db.ChangeTracker.Clear();
        var r = await new RecordCollection_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new RecordCollection_Command
        {
            CustomerId = s.CustomerId, Amount = amount, PaymentMode = PaymentMode.UPI, IdempotencyKey = Guid.NewGuid(), ShopId = s.ShopA,
            Allocations = picks.Select(p => new CollectionAllocationInput { CustomerLedgerId = p.Id, Amount = p.Amount }).ToList(),
        }, default);
        return r.IsSuccess ? null : r.Code;
    }

    [PostgreSqlC1Fact]
    public async Task A_upi_reference_is_used_once()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-ar-ref");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        await DueAsync(db, s, 1000m, s.ShopA, 2);

        var first = await Collect(db, s).Handle(new RecordCollection_Command
            { CustomerId = s.CustomerId, Amount = 100m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-777", IdempotencyKey = Guid.NewGuid(), ShopId = s.ShopA }, default);
        Assert.True(first.IsSuccess, first.Error);
        db.ChangeTracker.Clear();
        var dup = await Collect(db, s).Handle(new RecordCollection_Command
            { CustomerId = s.CustomerId, Amount = 100m, PaymentMode = PaymentMode.UPI, ReferenceNumber = " upi-syn-777 ", IdempotencyKey = Guid.NewGuid(), ShopId = s.ShopA }, default);
        Assert.False(dup.IsSuccess);
        Assert.Equal(CollectionErrors.DuplicateReference, dup.Code);

        // The same request sent again (same key) is the first collection, not a duplicate.
        db.ChangeTracker.Clear();
        var col = await db.CustomerCollections.AsNoTracking().SingleAsync(c => c.CustomerId == s.CustomerId);
        var replay = await Collect(db, s).Handle(new RecordCollection_Command
            { CustomerId = s.CustomerId, Amount = 100m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-777", IdempotencyKey = col.IdempotencyKey, ShopId = s.ShopA }, default);
        Assert.True(replay.IsSuccess, replay.Error);
        Assert.Equal(col.Id, replay.Data!.CollectionId);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.CustomerCollections.AsNoTracking().CountAsync(c => c.CustomerId == s.CustomerId));
    }

    [PostgreSqlC1Fact]
    public async Task One_opening_due_per_customer_per_entity()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-ar-open");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var post = new PostCustomerOpeningBalance_Handler(db, s.Tenant, s.Owner, new NoAudit());
        PostCustomerOpeningBalance_Command Cmd(decimal amount, Guid shop) => new()
            { CustomerId = s.CustomerId, Amount = amount, AsOfDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)), Reason = "Synthetic opening dues fixture", ShopId = shop };

        Assert.True((await post.Handle(Cmd(200m, s.ShopA), default)).IsSuccess);
        db.ChangeTracker.Clear();
        var atB = await post.Handle(Cmd(150m, s.ShopB), default);
        Assert.True(atB.IsSuccess, atB.Error);
        db.ChangeTracker.Clear();
        var againA = await post.Handle(Cmd(50m, s.ShopA), default);
        Assert.Equal("opening_balance_exists", againA.Code);

        db.ChangeTracker.Clear();
        var open = (await new GetOpenDues_Handler(db, s.Tenant).Handle(new GetOpenDues_Query { CustomerId = s.CustomerId }, default)).Data!;
        Assert.Equal(new[] { (s.EntityA, 200m), (s.EntityB, 150m) }, open.Select(o => (o.LegalEntityId!.Value, o.Open)).OrderBy(x => x.Item2 < 200m).ToArray());
        Assert.All(open, o => Assert.Equal("Opening due", o.Reference));
    }
}
