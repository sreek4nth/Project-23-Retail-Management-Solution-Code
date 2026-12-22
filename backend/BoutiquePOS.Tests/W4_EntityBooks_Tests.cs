using BoutiquePOS.Application.Features.Collections.RecordCollection;
using BoutiquePOS.Application.Features.Reports.CustomerBalances;
using BoutiquePOS.Application.Features.Reports.SupplierPayables;
using BoutiquePOS.Application.Features.SupplierPayments;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W4 slice 1 (NR-16, NR-17; checks W4-01 part, W4-02 part): every customer and supplier money record
// belongs to one shop's books and its legal entity. A collection pays only the dues of its own entity;
// reports show each entity and a consolidated total in which every row is counted once.
// SYNTHETIC: two made-up legal entities and shops; no customer data. Which entity owes or is owed for a
// cross-shop sale is DEC-01 and is NOT decided here: a record belongs to the shop where it was posted.
public class W4_EntityBooks_Tests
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

    private sealed record Seeded(TenantContext Tenant, As Owner, As Cashier, Guid EntityA, Guid EntityB, Guid ShopA, Guid ShopB, Guid CustomerId, Guid SupplierId);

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
        var cashier = new As(Guid.NewGuid(), "Cashier");
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        db.Users.Add(new User { Id = cashier.UserId, TenantId = tid, Email = $"cashier-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Cashier", Role = UserRole.Cashier, IsActive = true });
        var a = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
        var b = new LegalEntity { TenantId = tid, Name = "Synthetic Paints B Traders" };
        var shopA = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "C1", Name = "Synthetic main shop" };
        var shopB = new Shop { TenantId = tid, LegalEntityId = b.Id, Code = "C2", Name = "Synthetic second shop" };
        db.LegalEntities.AddRange(a, b);
        db.Shops.AddRange(shopA, shopB);
        db.UserShopGrants.Add(new UserShopGrant { TenantId = tid, UserId = cashier.UserId, ShopId = shopA.Id, Capability = ShopCapability.View, GrantedByUserId = owner.UserId });
        var customer = new Customer { TenantId = tid, Name = "Synthetic painter", MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true };
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W4-1", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        db.Customers.Add(customer);
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, cashier, a.Id, b.Id, shopA.Id, shopB.Id, customer.Id, supplier.Id);
    }

    private static CustomerLedger Due(Seeded s, decimal amount, Guid? shopId, string type = "Sale") => new()
    {
        TenantId = s.Tenant.TenantId, CustomerId = s.CustomerId, AmountDelta = amount, State = CustomerLedgerState.Posted,
        ReferenceType = type, ReferenceId = Guid.NewGuid(), ShopId = shopId, PostedAt = DateTime.UtcNow.AddDays(-3), CreatedByUserId = s.Owner.UserId,
    };

    [PostgreSqlC1Fact]
    public async Task Records_take_the_entity_of_their_shop_or_the_main_shop()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-books-fill");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var atB = Due(s, 300m, s.ShopB);
        var noShop = Due(s, 50m, null, "Adjustment");
        db.CustomerLedgers.AddRange(atB, noShop);
        db.SupplierLedgers.Add(new SupplierLedger
        {
            TenantId = s.Tenant.TenantId, SupplierId = s.SupplierId, MovementType = SupplierLedgerMovementType.BillPosted,
            ReferenceId = Guid.NewGuid(), AmountDelta = 1180m, Reason = "Synthetic bill", CreatedByUserId = s.Owner.UserId,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var rows = await db.CustomerLedgers.AsNoTracking().Where(l => l.CustomerId == s.CustomerId).ToListAsync();
        Assert.Equal((s.ShopB, s.EntityB), (rows.Single(r => r.Id == atB.Id).ShopId, rows.Single(r => r.Id == atB.Id).LegalEntityId));
        Assert.Equal((s.ShopA, s.EntityA), (rows.Single(r => r.Id == noShop.Id).ShopId, rows.Single(r => r.Id == noShop.Id).LegalEntityId));   // main shop = C1
        var bill = await db.SupplierLedgers.AsNoTracking().SingleAsync(l => l.SupplierId == s.SupplierId);
        Assert.Equal((s.ShopA, s.EntityA), (bill.ShopId, bill.LegalEntityId));   // no receipt shop known -> main shop
    }

    [PostgreSqlC1Fact]
    public async Task A_collection_pays_only_its_own_entity_and_reports_count_each_row_once()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-books-collect");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        db.CustomerLedgers.AddRange(Due(s, 500m, s.ShopA), Due(s, 300m, s.ShopB));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var collect = new RecordCollection_Handler(db, s.Tenant, s.Owner, new NoAudit());
        var atB = await collect.Handle(new RecordCollection_Command
            { CustomerId = s.CustomerId, Amount = 400m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-1", IdempotencyKey = Guid.NewGuid(), ShopId = s.ShopB }, default);
        Assert.True(atB.IsSuccess, atB.Error);
        // Only Shop B's 300 can be paid by Shop B's money; Shop A's 500 is not touched.
        Assert.Equal((300m, 100m, s.ShopB, s.EntityB), (atB.Data!.AppliedAmount, atB.Data.UnappliedAmount, atB.Data.ShopId!.Value, atB.Data.LegalEntityId!.Value));
        db.ChangeTracker.Clear();
        var paidRows = await db.CustomerCollectionAllocations.AsNoTracking()
            .Where(x => x.CustomerCollectionId == atB.Data.CollectionId).Select(x => x.CustomerLedger.LegalEntityId).ToListAsync();
        Assert.All(paidRows, e => Assert.Equal(s.EntityB, e));

        var report = new GetCustomerBalancesReport_Handler(db, s.Tenant);
        var all = (await report.Handle(new GetCustomerBalancesReport_Query(), default)).Data!;
        Assert.Equal(400m, all.TotalPostedBalance);   // 500 + 300 - 400
        Assert.Equal(new[] { (s.EntityA, 500m), (s.EntityB, -100m) },
            all.Entities.Select(e => (e.LegalEntityId!.Value, e.Total)).OrderBy(x => x.Item2 < 0).ToArray());
        Assert.Equal(all.TotalPostedBalance, all.Entities.Sum(e => e.Total));   // consolidated = sum of entities, no double count
        var onlyA = (await report.Handle(new GetCustomerBalancesReport_Query(s.EntityA), default)).Data!;
        Assert.Equal(500m, onlyA.Rows.Single().PostedBalance);
    }

    [PostgreSqlC1Fact]
    public async Task A_shop_the_user_cannot_see_is_refused_and_nothing_is_saved()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-books-denied");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        var refused = await new RecordCollection_Handler(db, s.Tenant, s.Cashier, new NoAudit()).Handle(new RecordCollection_Command
            { CustomerId = s.CustomerId, Amount = 10m, PaymentMode = PaymentMode.UPI, IdempotencyKey = Guid.NewGuid(), ShopId = s.ShopB }, default);
        Assert.False(refused.IsSuccess);
        Assert.Equal("shop_not_allowed", refused.Code);

        db.ChangeTracker.Clear();
        var paymentRefused = await new RecordSupplierPayment_Handler(db, s.Tenant, s.Cashier).Handle(new RecordSupplierPayment_Command
            { SupplierId = s.SupplierId, PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow), Amount = 10m, PaymentMode = PaymentMode.UPI, ShopId = s.ShopB }, default);
        Assert.False(paymentRefused.IsSuccess);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.CustomerCollections.AsNoTracking().CountAsync(c => c.CustomerId == s.CustomerId));
        Assert.Equal(0, await db.SupplierPayments.AsNoTracking().CountAsync(p => p.SupplierId == s.SupplierId));
    }

    [PostgreSqlC1Fact]
    public async Task A_supplier_payment_belongs_to_its_shop_and_payables_split_by_entity()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-books-pay");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        db.SupplierLedgers.AddRange(
            new SupplierLedger { TenantId = s.Tenant.TenantId, SupplierId = s.SupplierId, MovementType = SupplierLedgerMovementType.BillPosted, ReferenceId = Guid.NewGuid(), AmountDelta = 1000m, Reason = "Synthetic bill A", ShopId = s.ShopA, CreatedByUserId = s.Owner.UserId },
            new SupplierLedger { TenantId = s.Tenant.TenantId, SupplierId = s.SupplierId, MovementType = SupplierLedgerMovementType.BillPosted, ReferenceId = Guid.NewGuid(), AmountDelta = 600m, Reason = "Synthetic bill B", ShopId = s.ShopB, CreatedByUserId = s.Owner.UserId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var paid = await new RecordSupplierPayment_Handler(db, s.Tenant, s.Owner).Handle(new RecordSupplierPayment_Command
            { SupplierId = s.SupplierId, PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow), Amount = 250m, PaymentMode = PaymentMode.UPI, Reference = "NEFT-SYN-1", ShopId = s.ShopB }, default);
        Assert.True(paid.IsSuccess, paid.Error);
        db.ChangeTracker.Clear();
        var payment = await db.SupplierPayments.AsNoTracking().SingleAsync(p => p.Id == paid.Data!.SupplierPaymentId);
        var row = await db.SupplierLedgers.AsNoTracking().SingleAsync(l => l.ReferenceId == payment.Id);
        Assert.Equal((s.ShopB, s.EntityB, s.EntityB), (payment.ShopId!.Value, payment.LegalEntityId!.Value, row.LegalEntityId!.Value));

        var report = new GetSupplierPayablesReport_Handler(db, s.Tenant);
        var all = (await report.Handle(new GetSupplierPayablesReport_Query(), default)).Data!;
        Assert.Equal(1350m, all.TotalPayable);
        Assert.Equal(all.TotalPayable, all.Entities.Sum(e => e.Total));
        Assert.Equal(350m, all.Entities.Single(e => e.LegalEntityId == s.EntityB).Total);
        var onlyB = (await report.Handle(new GetSupplierPayablesReport_Query(s.EntityB), default)).Data!;
        Assert.Equal(350m, onlyB.TotalPayable);
    }
}
