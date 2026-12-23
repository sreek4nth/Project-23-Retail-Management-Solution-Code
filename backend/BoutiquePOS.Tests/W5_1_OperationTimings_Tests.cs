using BoutiquePOS.Application.Features.Operations;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Operations;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W5.1-3 (W5.1-03; POS-18, OPS-11, OPS-13): measured server posting times from the operation journal.
//   - p50 / p95 / slowest over first attempts that finished (nearest rank); retried, failed, pending and uncertain
//     attempts are counted; a retried attempt is not timed;
//   - a manager sees only the shops granted (plus records without a shop), the owner everything; a cashier is refused;
//   - at most 31 days.
// SYNTHETIC records only.
public class W5_1_OperationTimings_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    [Fact]
    public void Nearest_rank_percentiles()
    {
        var values = Enumerable.Range(1, 20).Select(i => (long)(i * 100)).ToList();
        Assert.Equal(1000, Percentile.NearestRank(values, 50));
        Assert.Equal(1900, Percentile.NearestRank(values, 95));
        Assert.Equal(100, Percentile.NearestRank(values, 1));
        Assert.Null(Percentile.NearestRank(new List<long>(), 95));
    }

    [PostgreSqlC1Fact]
    public async Task Posting_times_by_type_follow_the_users_shops()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w51-3-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var managerB = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var cashier = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        var start = DateTime.UtcNow.AddHours(-2);

        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            foreach (var (u, role) in new[] { (owner, UserRole.BoutiqueOwner), (managerB, UserRole.StoreManager), (cashier, UserRole.Cashier) })
                seed.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = "Demo " + role, Role = role, IsActive = true });
            var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Entity" };
            var a = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "A1", Name = "Synthetic shop A" };
            var b = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "B1", Name = "Synthetic shop B" };
            seed.LegalEntities.Add(entity);
            seed.Shops.AddRange(a, b);
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = managerB.UserId, ShopId = b.Id, Capability = ShopCapability.View, GrantedByUserId = owner.UserId });

            OperationAttempt Attempt(Guid? shop, OperationAttemptStatus status, int ms, int count = 1, string type = OperationJournal.Sale, DateTime? last = null) => new()
            {
                TenantId = tid, OperationKey = "w51-3-" + Guid.NewGuid().ToString("N")[..16], OperationType = type, Status = status,
                UserId = cashier.UserId, ShopId = shop, StartedAt = start, LastAttemptAt = last ?? start.AddMilliseconds(ms),
                FinishedAt = status == OperationAttemptStatus.Pending ? null : start.AddMilliseconds(ms), AttemptCount = count,
            };
            for (var i = 1; i <= 20; i++) seed.Set<OperationAttempt>().Add(Attempt(b.Id, OperationAttemptStatus.Posted, i * 100));
            seed.Set<OperationAttempt>().Add(Attempt(b.Id, OperationAttemptStatus.Failed, 50));
            seed.Set<OperationAttempt>().Add(Attempt(b.Id, OperationAttemptStatus.Posted, 9000, count: 2));        // retried: not timed
            seed.Set<OperationAttempt>().Add(Attempt(b.Id, OperationAttemptStatus.Pending, 0, last: start));         // no outcome, old: uncertain
            seed.Set<OperationAttempt>().Add(Attempt(a.Id, OperationAttemptStatus.Posted, 7000));                    // other shop
            seed.Set<OperationAttempt>().Add(Attempt(null, OperationAttemptStatus.Posted, 300, type: OperationJournal.Return));
            await seed.SaveChangesAsync();
        }

        async Task<BoutiquePOS.Application.Common.Result<OperationTimings_Response>> Ask(As who, DateTime? from = null, DateTime? to = null)
        {
            await using var db = new BoutiqueDbContext(options, tenant);
            return await new GetOperationTimings_Handler(db, tenant, who).Handle(new GetOperationTimings_Query { From = from, To = to }, default);
        }

        var asManager = await Ask(managerB);
        Assert.True(asManager.IsSuccess, asManager.Error);
        Assert.True(asManager.Data!.LimitedToYourShops);
        var sale = asManager.Data.Rows.Single(r => r.OperationType == OperationJournal.Sale);
        Assert.Equal((23, 21, 1, 0, 1, 1), (sale.Attempts, sale.Posted, sale.Failed, sale.Pending, sale.Uncertain, sale.Retried));
        Assert.Equal(21, sale.Timed);                     // 20 posted + 1 failed, first attempts only
        Assert.Equal((1000L, 1900L, 2000L), (sale.P50Ms!.Value, sale.P95Ms!.Value, sale.MaxMs!.Value));
        Assert.Contains(asManager.Data.Rows, r => r.OperationType == OperationJournal.Return);   // no shop: shown

        var asOwner = await Ask(owner);
        Assert.False(asOwner.Data!.LimitedToYourShops);
        var ownerSale = asOwner.Data.Rows.Single(r => r.OperationType == OperationJournal.Sale);
        Assert.Equal((24, 7000L), (ownerSale.Attempts, ownerSale.MaxMs!.Value));

        Assert.Equal(OperationTimingErrors.Forbidden, (await Ask(cashier)).Code);
        Assert.Equal(OperationTimingErrors.Range, (await Ask(owner, DateTime.UtcNow.AddDays(-40), DateTime.UtcNow)).Code);
    }
}
