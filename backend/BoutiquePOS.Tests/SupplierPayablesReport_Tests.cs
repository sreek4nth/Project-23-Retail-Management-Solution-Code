using BoutiquePOS.Application.Features.Reports.SupplierPayables;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BoutiquePOS.Tests;

public class SupplierPayablesReport_Tests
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

    private static BoutiqueDbContext NewDb(Guid tid)
    {
        var opts = new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(ConnectionString).Options;
        return new BoutiqueDbContext(opts, new TestTenantContext { TenantId = tid });
    }

    private static async Task<Guid> SeedSupplier(BoutiqueDbContext db, Guid tid, string code)
    {
        var s = new BoutiquePOS.Domain.Entities.Supplier.Supplier
        {
            TenantId = tid, SupplierCode = code, Name = "Test Supplier",
            IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Suppliers.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static void AddLedger(BoutiqueDbContext db, Guid tid, Guid sup,
        SupplierLedgerMovementType type, decimal delta, DateTime at)
        => db.SupplierLedgers.Add(new SupplierLedger
        {
            TenantId = tid, SupplierId = sup, MovementType = type, ReferenceId = Guid.NewGuid(),
            AmountDelta = delta, Reason = "Test", CreatedByUserId = Guid.NewGuid(), OccurredAt = at,
        });

    private static Task<BoutiquePOS.Application.Common.Result<SupplierPayablesReportResponse>> Run(
        BoutiqueDbContext db, Guid tid)
        => new GetSupplierPayablesReport_Handler(db, new TestTenantContext { TenantId = tid })
            .Handle(new GetSupplierPayablesReport_Query(), CancellationToken.None);

    [Fact]
    public async Task GoldenDay_BillThreeThirty_MinusPaymentHundred_IsTwoThirty()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var sup = await SeedSupplier(db, tid, "00123");
        AddLedger(db, tid, sup, SupplierLedgerMovementType.BillPosted, 330m, DateTime.UtcNow.AddHours(-2));
        AddLedger(db, tid, sup, SupplierLedgerMovementType.PaymentPosted, -100m, DateTime.UtcNow.AddHours(-1));
        await db.SaveChangesAsync();

        var r = await Run(db, tid);

        var row = Assert.Single(r.Data!.Rows);
        Assert.Equal(230m, row.PayableBalance);
        Assert.Equal(230m, r.Data.TotalPayable);
        Assert.Equal("00123", row.SupplierCode);
    }

    [Fact]
    public async Task PurchaseReturnCredit_ReducesPayable()
    {
        var tid = Guid.NewGuid();
        using var db = NewDb(tid);
        var sup = await SeedSupplier(db, tid, "S-1");
        AddLedger(db, tid, sup, SupplierLedgerMovementType.BillPosted, 330m, DateTime.UtcNow.AddHours(-3));
        AddLedger(db, tid, sup, SupplierLedgerMovementType.PaymentPosted, -100m, DateTime.UtcNow.AddHours(-2));
        AddLedger(db, tid, sup, SupplierLedgerMovementType.PurchaseReturnCredit, -40m, DateTime.UtcNow.AddHours(-1));
        await db.SaveChangesAsync();

        var row = Assert.Single((await Run(db, tid)).Data!.Rows);

        Assert.Equal(190m, row.PayableBalance);
    }

    [Fact]
    public async Task OtherTenantLedger_DoesNotLeakIn()
    {
        var tid = Guid.NewGuid();
        var other = Guid.NewGuid();
        using var db = NewDb(tid);
        using var dbOther = NewDb(other);
        var mine = await SeedSupplier(db, tid, "S-MINE");
        var theirs = await SeedSupplier(dbOther, other, "S-THEIRS");
        AddLedger(db, tid, mine, SupplierLedgerMovementType.BillPosted, 100m, DateTime.UtcNow.AddHours(-1));
        AddLedger(dbOther, other, theirs, SupplierLedgerMovementType.BillPosted, 999m, DateTime.UtcNow.AddHours(-1));
        await db.SaveChangesAsync();
        await dbOther.SaveChangesAsync();

        var r = await Run(db, tid);

        Assert.Equal(100m, r.Data!.TotalPayable);
        Assert.Single(r.Data.Rows);
    }
}