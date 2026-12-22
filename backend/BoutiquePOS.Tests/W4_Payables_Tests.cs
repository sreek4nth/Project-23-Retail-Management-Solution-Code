using BoutiquePOS.Application.Features.Reports.SupplierPayables;
using BoutiquePOS.Application.Features.SupplierPayments;
using BoutiquePOS.Domain.Entities;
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

// W4 slice 3 (NR-17; check W4-02; inherited gap G-19). Supplier payables per entity:
//   - G-19: a supplier cannot be paid more than is still owed in these books (advances need DEC-07b);
//   - a payment pays chosen bills (the rest oldest first); more than open on a bill, or another entity's bill,
//     is refused and nothing is saved;
//   - a non-cash payment is reversed once, with a reason, putting the amount back on the same bills; a cash
//     payment is not reversed here; only an owner or manager reverses;
//   - payments from before W4 (no bill allocations) still reduce the oldest bills, as in the payables ageing.
// SYNTHETIC entities, shops, supplier, bills and amounts only.
public class W4_Payables_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid EntityA, Guid ShopA, Guid ShopB, Guid SupplierId);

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
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W4-3", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, a.Id, shopA.Id, shopB.Id, supplier.Id);
    }

    private static RecordSupplierPayment_Command Pay(Seeded s, decimal amount, Guid shopId, PaymentMode mode = PaymentMode.UPI, params (Guid Bill, decimal Amount)[] picks) => new()
    {
        SupplierId = s.SupplierId, PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow), Amount = amount, PaymentMode = mode,
        Reference = "NEFT-SYN-" + Guid.NewGuid().ToString("N")[..6], ShopId = shopId,
        Allocations = picks.Select(p => new SupplierAllocationInput { SupplierBillId = p.Bill, Amount = p.Amount }).ToList(),
    };

    private static async Task<Dictionary<Guid, decimal>> OpenAsync(BoutiqueDbContext db, Seeded s, Guid shopId)
    {
        db.ChangeTracker.Clear();
        var r = await new GetSupplierOpenBills_Handler(db, s.Tenant, s.Owner).Handle(new GetSupplierOpenBills_Query { SupplierId = s.SupplierId, ShopId = shopId }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!.Bills.ToDictionary(b => b.SupplierBillId, b => b.Open);
    }

    [PostgreSqlC1Fact]
    public async Task G19_a_supplier_is_not_paid_more_than_is_owed_in_these_books()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-ap-g19");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var pay = new RecordSupplierPayment_Handler(db, s.Tenant, s.Owner);

        var nothingOwed = await pay.Handle(Pay(s, 100m, s.ShopA), default);
        Assert.Equal(SupplierPaymentErrors.Overpayment, nothingOwed.Code);

        await W4_TestPayables.PostedBillAsync(db, s.Tenant.TenantId, s.SupplierId, 500m, s.Owner.UserId, s.ShopA, "SYN-501");
        await W4_TestPayables.PostedBillAsync(db, s.Tenant.TenantId, s.SupplierId, 900m, s.Owner.UserId, s.ShopB, "SYN-B-901");   // other entity
        db.ChangeTracker.Clear();
        var tooMuch = await pay.Handle(Pay(s, 600m, s.ShopA), default);   // Shop B's bill cannot cover Shop A's payment
        Assert.Equal(SupplierPaymentErrors.Overpayment, tooMuch.Code);
        Assert.Contains("500.00 owed", tooMuch.Error);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.SupplierPayments.AsNoTracking().CountAsync(p => p.SupplierId == s.SupplierId));

        var exact = await pay.Handle(Pay(s, 500m, s.ShopA), default);
        Assert.True(exact.IsSuccess, exact.Error);
        db.ChangeTracker.Clear();
        Assert.Equal(SupplierPaymentErrors.Overpayment, (await pay.Handle(Pay(s, 0.01m, s.ShopA), default)).Code);   // now nothing is owed in A
    }

    [PostgreSqlC1Fact]
    public async Task A_payment_pays_chosen_bills_and_refuses_too_much_or_another_entity()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-ap-choose");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var older = await W4_TestPayables.PostedBillAsync(db, s.Tenant.TenantId, s.SupplierId, 300m, s.Owner.UserId, s.ShopA, "SYN-301", daysAgo: 20);
        var newer = await W4_TestPayables.PostedBillAsync(db, s.Tenant.TenantId, s.SupplierId, 200m, s.Owner.UserId, s.ShopA, "SYN-302", daysAgo: 2);
        var other = await W4_TestPayables.PostedBillAsync(db, s.Tenant.TenantId, s.SupplierId, 400m, s.Owner.UserId, s.ShopB, "SYN-B-401");
        var pay = new RecordSupplierPayment_Handler(db, s.Tenant, s.Owner);

        async Task<string?> Code(RecordSupplierPayment_Command c) { db.ChangeTracker.Clear(); var r = await pay.Handle(c, default); return r.IsSuccess ? null : r.Code; }
        Assert.Equal(SupplierPaymentErrors.OverAllocation, await Code(Pay(s, 300m, s.ShopA, PaymentMode.UPI, (newer, 300m))));
        Assert.Equal(SupplierPaymentErrors.BadAllocation, await Code(Pay(s, 100m, s.ShopA, PaymentMode.UPI, (other, 100m))));
        Assert.Equal(SupplierPaymentErrors.OverAllocation, await Code(Pay(s, 100m, s.ShopA, PaymentMode.UPI, (older, 80m), (newer, 80m))));
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.SupplierPayments.AsNoTracking().CountAsync(p => p.SupplierId == s.SupplierId));

        db.ChangeTracker.Clear();
        var paid = await pay.Handle(Pay(s, 250m, s.ShopA, PaymentMode.UPI, (newer, 200m)), default);
        Assert.True(paid.IsSuccess, paid.Error);
        Assert.Equal(new[] { (newer, 200m), (older, 50m) }, paid.Data!.Allocations.Select(a => (a.SupplierBillId, a.Amount)).ToArray());   // rest oldest first
        var open = await OpenAsync(db, s, s.ShopA);
        Assert.Equal(250m, open[older]);
        Assert.False(open.ContainsKey(newer));   // fully paid
        Assert.Equal(400m, (await OpenAsync(db, s, s.ShopB))[other]);   // other entity untouched
    }

    [PostgreSqlC1Fact]
    public async Task A_non_cash_payment_is_reversed_once_and_reopens_the_same_bills()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-ap-reverse");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var bill = await W4_TestPayables.PostedBillAsync(db, s.Tenant.TenantId, s.SupplierId, 1000m, s.Owner.UserId, s.ShopA, "SYN-1001");
        var pay = new RecordSupplierPayment_Handler(db, s.Tenant, s.Owner);
        var paid = await pay.Handle(Pay(s, 600m, s.ShopA), default);
        Assert.True(paid.IsSuccess, paid.Error);
        Assert.Equal(400m, (await OpenAsync(db, s, s.ShopA))[bill]);

        var cashier = new As(Guid.NewGuid(), "Cashier");
        var denied = await new ReverseSupplierPayment_Handler(db, s.Tenant, cashier)
            .Handle(new ReverseSupplierPayment_Command { SupplierPaymentId = paid.Data!.SupplierPaymentId, Reason = "Synthetic wrong amount" }, default);
        Assert.Equal(SupplierPaymentErrors.Forbidden, denied.Code);

        db.ChangeTracker.Clear();
        var reverse = new ReverseSupplierPayment_Handler(db, s.Tenant, s.Owner);
        var done = await reverse.Handle(new ReverseSupplierPayment_Command { SupplierPaymentId = paid.Data.SupplierPaymentId, Reason = "Synthetic wrong amount" }, default);
        Assert.True(done.IsSuccess, done.Error);
        Assert.NotNull(done.Data!.ReversedAt);
        Assert.All(done.Data.Bills, b => Assert.True(b.Reversed));
        db.ChangeTracker.Clear();
        var again = await reverse.Handle(new ReverseSupplierPayment_Command { SupplierPaymentId = paid.Data.SupplierPaymentId, Reason = "Synthetic again" }, default);
        Assert.Equal(SupplierPaymentErrors.AlreadyReversed, again.Code);

        Assert.Equal(1000m, (await OpenAsync(db, s, s.ShopA))[bill]);   // the same bill is owed again
        var report = (await new GetSupplierPayablesReport_Handler(db, s.Tenant).Handle(new GetSupplierPayablesReport_Query(s.EntityA), default)).Data!;
        Assert.Equal(1000m, report.TotalPayable);   // bill 1000 - payment 600 + reversal 600
        Assert.Equal(1, await db.SupplierLedgers.AsNoTracking().CountAsync(l => l.SupplierId == s.SupplierId && l.MovementType == SupplierLedgerMovementType.PaymentReversed));

        // A cash payment is not reversed here.
        db.ChangeTracker.Clear();
        await TestShifts.EnsureOpenAsync(db, s.Tenant.TenantId, s.Owner.UserId);
        db.ChangeTracker.Clear();
        var cash = await pay.Handle(Pay(s, 100m, s.ShopA, PaymentMode.Cash), default);
        Assert.True(cash.IsSuccess, cash.Error);
        db.ChangeTracker.Clear();
        var cashReverse = await reverse.Handle(new ReverseSupplierPayment_Command { SupplierPaymentId = cash.Data!.SupplierPaymentId, Reason = "Synthetic" }, default);
        Assert.Equal(SupplierPaymentErrors.CashNotReversible, cashReverse.Code);
    }

    [PostgreSqlC1Fact]
    public async Task Payments_from_before_W4_still_reduce_the_oldest_bills()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-ap-legacy");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var first = await W4_TestPayables.PostedBillAsync(db, s.Tenant.TenantId, s.SupplierId, 300m, s.Owner.UserId, s.ShopA, "SYN-OLD-1", daysAgo: 30);
        var second = await W4_TestPayables.PostedBillAsync(db, s.Tenant.TenantId, s.SupplierId, 300m, s.Owner.UserId, s.ShopA, "SYN-OLD-2", daysAgo: 10);
        // An old payment of 400 with no bill allocations (as recorded before W4).
        var legacy = new SupplierPayment { TenantId = s.Tenant.TenantId, SupplierId = s.SupplierId, PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5)),
            Amount = 400m, PaymentMode = PaymentMode.UPI, PostedByUserId = s.Owner.UserId, ShopId = s.ShopA };
        db.SupplierPayments.Add(legacy);
        db.SupplierLedgers.Add(new SupplierLedger { TenantId = s.Tenant.TenantId, SupplierId = s.SupplierId, MovementType = SupplierLedgerMovementType.PaymentPosted,
            ReferenceId = legacy.Id, AmountDelta = -400m, Reason = "Synthetic old payment", ShopId = s.ShopA, CreatedByUserId = s.Owner.UserId });
        await db.SaveChangesAsync();

        var open = await OpenAsync(db, s, s.ShopA);
        Assert.False(open.ContainsKey(first));          // 300 paid by the old payment
        Assert.Equal(200m, open[second]);               // remaining 100 of the old payment
        var report = (await new GetSupplierPayablesReport_Handler(db, s.Tenant).Handle(new GetSupplierPayablesReport_Query(s.EntityA), default)).Data!;
        Assert.Equal(open.Values.Sum(), report.TotalPayable);   // open bills agree with the payable
    }
}
