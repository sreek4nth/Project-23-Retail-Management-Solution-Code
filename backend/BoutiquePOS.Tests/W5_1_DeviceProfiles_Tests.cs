using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Admin;
using BoutiquePOS.Application.Features.Shifts.OpenShift;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W5.1-2a (W5.1-02; HW-02, HW-03, HW-07, HW-08): scanner and printer profiles.
//   - owner: whole-business and shop profiles; manager: only shops they may manage; a view-only manager and a cashier
//     may not change anything; invalid scanner input settings are refused;
//   - each change is a new version; a change made on an older version is refused;
//   - a test result needs Passed / Failed (and a note when it failed);
//   - the counter gets the active profile of its own counter first, then its shop, then the whole business.
// SYNTHETIC shops, people and devices only.
public class W5_1_DeviceProfiles_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    [PostgreSqlC1Fact]
    public async Task Device_profiles_follow_roles_versions_and_the_counter()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        var options = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w51-2a-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var managerB = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var viewerB = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        var cashierB = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        var cashierNoShift = new As(Guid.NewGuid(), nameof(UserRole.Cashier));
        Guid shopA, shopB, counterA, counterB;
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            foreach (var (u, role) in new[] { (owner, UserRole.BoutiqueOwner), (managerB, UserRole.StoreManager), (viewerB, UserRole.StoreManager), (cashierB, UserRole.Cashier), (cashierNoShift, UserRole.Cashier) })
                seed.Users.Add(new User { Id = u.UserId, TenantId = tid, Email = $"{u.UserId:N}@demo.test", PasswordHash = "x", FullName = "Demo " + role, Role = role, IsActive = true });
            var entity = new LegalEntity { TenantId = tid, Name = "Synthetic Entity" };
            var a = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "A1", Name = "Synthetic shop A" };
            var b = new Shop { TenantId = tid, LegalEntityId = entity.Id, Code = "B1", Name = "Synthetic shop B" };
            var ka = new Counter { TenantId = tid, ShopId = a.Id, Code = "KA", Name = "Counter A" };
            var kb = new Counter { TenantId = tid, ShopId = b.Id, Code = "KB", Name = "Counter B" };
            seed.LegalEntities.Add(entity); seed.Shops.AddRange(a, b); seed.Counters.AddRange(ka, kb);
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = managerB.UserId, ShopId = b.Id, Capability = ShopCapability.ManageShop, GrantedByUserId = owner.UserId });
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = viewerB.UserId, ShopId = b.Id, Capability = ShopCapability.View, GrantedByUserId = owner.UserId });
            seed.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = cashierB.UserId, ShopId = b.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId });
            await seed.SaveChangesAsync();
            (shopA, shopB, counterA, counterB) = (a.Id, b.Id, ka.Id, kb.Id);
        }

        async Task<Result<DeviceProfileItem>> Save(As who, SaveDeviceProfile_Command c)
        {
            await using var db = new BoutiqueDbContext(options, tenant);
            return await new SaveDeviceProfile_Handler(db, tenant, who, new NoAudit()).Handle(c, default);
        }
        SaveDeviceProfile_Command Scanner(Guid? shop = null, Guid? counter = null) => new()
        {
            Kind = "Scanner", Alias = "Synthetic scanner", Model = "Synthetic scanner model", Connection = "USB keyboard mode",
            ShopId = shop, CounterId = counter, ScannerPrefix = "]C1", ScannerTerminator = "Tab", DuplicateWindowMs = 60,
        };

        // owner: whole business
        var whole = await Save(owner, Scanner());
        Assert.True(whole.IsSuccess, whole.Error);
        Assert.Equal((1, "Tab", 60, "]C1"), (whole.Data!.Version, whole.Data.ScannerTerminator, whole.Data.DuplicateWindowMs, whole.Data.ScannerPrefix));

        // manager: own shop only; view-only manager and cashier: nothing
        var printerB = await Save(managerB, new SaveDeviceProfile_Command { Kind = "Printer", Alias = "Synthetic printer", Model = "Synthetic dot-matrix", Connection = "USB", ShopId = shopB, CounterId = counterB, PaperLayout = "text-80 on continuous paper" });
        Assert.True(printerB.IsSuccess, printerB.Error);
        Assert.Equal(("Synthetic shop B", "Counter B"), (printerB.Data!.ShopName, printerB.Data.CounterName));
        Assert.Equal(DeviceErrors.Forbidden, (await Save(managerB, Scanner())).Code);
        Assert.Equal(DeviceErrors.Forbidden, (await Save(managerB, Scanner(shopA))).Code);
        Assert.Equal(DeviceErrors.Forbidden, (await Save(viewerB, Scanner(shopB))).Code);
        Assert.Equal(DeviceErrors.Forbidden, (await Save(cashierB, Scanner(shopB))).Code);

        // invalid input
        var spaced = Scanner(shopB); spaced.ScannerPrefix = "a b";
        Assert.Equal(DeviceErrors.Invalid, (await Save(owner, spaced)).Code);
        var slow = Scanner(shopB); slow.DuplicateWindowMs = 2000;
        Assert.Equal(DeviceErrors.Invalid, (await Save(owner, slow)).Code);
        var key = Scanner(shopB); key.ScannerTerminator = "Space";
        Assert.Equal(DeviceErrors.Invalid, (await Save(owner, key)).Code);
        Assert.Equal(DeviceErrors.Invalid, (await Save(owner, Scanner(shopB, counterA))).Code);   // counter of another shop

        // versions
        var stale = Scanner(); stale.Id = whole.Data.Id; stale.ExpectedVersion = 0; stale.Alias = "Renamed";
        Assert.Equal(DeviceErrors.Changed, (await Save(owner, stale)).Code);
        var next = Scanner(); next.Id = whole.Data.Id; next.ExpectedVersion = 1; next.Alias = "Renamed";
        var v2 = await Save(owner, next);
        Assert.True(v2.IsSuccess, v2.Error);
        Assert.Equal((2, "Renamed"), (v2.Data!.Version, v2.Data.Alias));
        Assert.Equal(DeviceErrors.Changed, (await Save(owner, next)).Code);   // still says version 1

        // test results
        async Task<Result<DeviceProfileItem>> Test(As who, Guid id, string outcome, string? note)
        {
            await using var db = new BoutiqueDbContext(options, tenant);
            return await new RecordDeviceTest_Handler(db, tenant, who, new NoAudit()).Handle(new RecordDeviceTest_Command { Id = id, Outcome = outcome, Note = note }, default);
        }
        Assert.Equal(DeviceErrors.Invalid, (await Test(managerB, printerB.Data.Id, "Failed", null)).Code);
        Assert.Equal(DeviceErrors.Forbidden, (await Test(managerB, whole.Data.Id, "Passed", null)).Code);
        var tested = await Test(managerB, printerB.Data.Id, "Passed", "Synthetic sample aligned on screen only");
        Assert.True(tested.IsSuccess, tested.Error);
        Assert.Equal(("Passed", 1), (tested.Data!.LastTestOutcome, tested.Data.Version));
        // W5.1-5: a change makes a new version that has not been tested; the earlier test does not carry over
        var printerChange = new SaveDeviceProfile_Command { Id = printerB.Data.Id, ExpectedVersion = 1, Kind = "Printer", Alias = "Synthetic printer", Model = "Synthetic dot-matrix", Connection = "USB", ShopId = shopB, CounterId = counterB, PaperLayout = "text-40 on continuous paper" };
        var printerV2 = await Save(managerB, printerChange);
        Assert.True(printerV2.IsSuccess, printerV2.Error);
        Assert.Equal((2, (string?)null, (DateTime?)null), (printerV2.Data!.Version, printerV2.Data.LastTestOutcome, printerV2.Data.LastTestAt));

        // the counter's profiles
        await using (var db = new BoutiqueDbContext(options, tenant))
        {
            var shift = await new OpenShift_Handler(db, tenant, cashierB, new NoAudit()).Handle(new OpenShift_Command { OpeningFloat = 0m, ShopId = shopB, CounterId = counterB }, default);
            Assert.True(shift.IsSuccess, shift.Error);
        }
        async Task<DevicesForMyCounter_Response> Mine(As who)
        {
            await using var db = new BoutiqueDbContext(options, tenant);
            var r = await new GetDevicesForMyCounter_Handler(db, tenant, who).Handle(new GetDevicesForMyCounter_Query(), default);
            Assert.True(r.IsSuccess, r.Error);
            return r.Data!;
        }
        var mine = await Mine(cashierB);
        Assert.Equal((whole.Data.Id, printerB.Data.Id), (mine.Scanner!.Id, mine.Printer!.Id));
        var shopScanner = await Save(managerB, Scanner(shopB));
        Assert.True(shopScanner.IsSuccess, shopScanner.Error);
        Assert.Equal(shopScanner.Data!.Id, (await Mine(cashierB)).Scanner!.Id);           // the shop's beats the whole business
        var off = Scanner(shopB); off.Id = shopScanner.Data.Id; off.ExpectedVersion = 1; off.IsActive = false;
        Assert.True((await Save(managerB, off)).IsSuccess);
        Assert.Equal(whole.Data.Id, (await Mine(cashierB)).Scanner!.Id);                   // not active: not used
        var none = await Mine(cashierNoShift);
        Assert.Equal(whole.Data.Id, none.Scanner!.Id);
        Assert.Null(none.Printer);                                                          // no shift: whole business only

        // lists
        await using (var db = new BoutiqueDbContext(options, tenant))
        {
            await using var dbA = new BoutiqueDbContext(options, tenant);
            Assert.True((await new SaveDeviceProfile_Handler(dbA, tenant, owner, new NoAudit()).Handle(Scanner(shopA), default)).IsSuccess);
            var listB = await new ListDeviceProfiles_Handler(db, tenant, managerB).Handle(new ListDeviceProfiles_Query(), default);
            Assert.True(listB.IsSuccess, listB.Error);
            Assert.DoesNotContain(listB.Data!, d => d.ShopId == shopA);
            Assert.Contains(listB.Data!, d => d.ShopId == null);
            Assert.Equal(DeviceErrors.Forbidden, (await new ListDeviceProfiles_Handler(db, tenant, cashierB).Handle(new ListDeviceProfiles_Query(), default)).Code);
        }
    }
}
