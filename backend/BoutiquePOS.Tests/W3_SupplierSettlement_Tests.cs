using BoutiquePOS.Application.Features.Purchasing;
using BoutiquePOS.Application.Features.SupplierBills;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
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

// W3 slice 4 (NR-12, NR-17; check W3-02): supplier terms are frozen on each bill when it posts; a later
// cash discount reduces the amount owed once (never the bill, never stock cost); a reversal adds it back
// once, also when two reversals run at once or a reversal is retried; the bill's settlement view shows
// the unchanged bill and the ledger rows.
//
// SYNTHETIC WORKSHEET - NOT ACCOUNTANT-APPROVED (DEC-04f open: how a cash discount is worked out and
// booked). Bill: 10 x 100.00 + GST 180.00 = 1180.00. Terms: 30 days credit, 2% cash discount within
// 10 days. Cash discount typed as 23.60 (2% of the bill total, synthetic). Owed after it: 1156.40;
// after its reversal: 1180.00; after a new cash discount of 20.00: 1160.00.
public class W3_SupplierSettlement_Tests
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

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid SupplierId, Guid VariantId);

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
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W3-4", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        var category = new Category { TenantId = tid, Name = "Paints" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 4L", ProductCode = "SEMU", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SEMU-4L", CostPrice = 100m, SellingPrice = 160m, IsActive = true };
        db.Suppliers.Add(supplier);
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, supplier.Id, variant.Id);
    }

    private static DateOnly IndiaToday() => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time")));

    private static string Key(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..12];

    private static async Task SetTermsAsync(BoutiqueDbContext db, Seeded s, int? credit, decimal? percent, int? days)
    {
        var r = await new SetSupplierTerms_Handler(db, s.Tenant, s.Owner, new NoAudit())
            .Handle(new SetSupplierTerms_Command { SupplierId = s.SupplierId, CreditDays = credit, CashDiscountPercent = percent, CashDiscountDays = days }, default);
        Assert.True(r.IsSuccess, r.Error);
    }

    private static async Task<Guid> PostBillAsync(BoutiqueDbContext db, Seeded s, string billNumber, DateOnly billDate)
    {
        var r = await new PostDirectPurchase_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new PostDirectPurchase_Command
        {
            OperationKey = Key("w3-dp"), SupplierId = s.SupplierId, BillNumber = billNumber, BillDate = billDate,
            Lines = new List<DirectPurchaseLineInput> { new() { ProductVariantId = s.VariantId, Quantity = 10, UnitCost = 100m, TaxRate = 18m, TaxAmount = 180m } },
        }, default);
        Assert.True(r.IsSuccess, r.Error);
        Assert.Equal(1180m, r.Data!.GrandTotal);
        db.ChangeTracker.Clear();
        return r.Data.SupplierBillId;
    }

    private static PostSupplierCashDiscount_Command Discount(Guid billId, decimal amount, string? key = null) => new()
    {
        OperationKey = key ?? Key("w3-cd"), SupplierBillId = billId, DiscountDate = IndiaToday(), Amount = amount, Reference = "Supplier credit note CN-1",
    };

    private static async Task<decimal> OwedAsync(BoutiqueDbContext db) =>
        await db.SupplierLedgers.AsNoTracking().SumAsync(l => l.AmountDelta);

    [PostgreSqlC1Fact]
    public async Task Terms_are_frozen_on_the_bill_when_it_posts()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-terms");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        await SetTermsAsync(db, s, 30, 2.00m, 10);

        var billDate = IndiaToday().AddDays(-1);
        var billId = await PostBillAsync(db, s, "SPD/T1", billDate);

        // Terms change later: the posted bill keeps its own.
        await SetTermsAsync(db, s, 15, null, null);
        db.ChangeTracker.Clear();
        var settlement = (await new GetSupplierBillSettlement_Handler(db, s.Tenant)
            .Handle(new GetSupplierBillSettlement_Query { SupplierBillId = billId }, default)).Data!;
        Assert.Equal(billDate.AddDays(30), settlement.DueDate);
        Assert.Equal(2.00m, settlement.TermsCashDiscountPercent);
        Assert.Equal(billDate.AddDays(10), settlement.CashDiscountUntil);
        Assert.Equal(1180m, settlement.NetOwed);

        var terms = (await new GetSupplierTerms_Handler(db, s.Tenant).Handle(new GetSupplierTerms_Query { SupplierId = s.SupplierId }, default)).Data!;
        Assert.Equal((15, (decimal?)null, (int?)null), (terms.CreditDays!.Value, terms.CashDiscountPercent, terms.CashDiscountDays));

        // A cash discount inside the window is marked within terms.
        var cd = await new PostSupplierCashDiscount_Handler(db, s.Tenant, s.Owner).Handle(Discount(billId, 23.60m), default);
        Assert.True(cd.IsSuccess, cd.Error);
        Assert.True(cd.Data!.WithinTerms);

        // Half-given terms are refused.
        var half = await new SetSupplierTerms_Handler(db, s.Tenant, s.Owner, new NoAudit())
            .Handle(new SetSupplierTerms_Command { SupplierId = s.SupplierId, CashDiscountPercent = 2m }, default);
        Assert.Equal(SupplierSettlementErrors.Invalid, half.Code);
    }

    [PostgreSqlC1Fact]
    public async Task A_cash_discount_counts_once_and_its_reversal_counts_once()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-cd");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        await SetTermsAsync(db, s, 30, 2.00m, 10);
        // Bill 20 days old: the 10-day cash-discount window has passed.
        var billId = await PostBillAsync(db, s, "SPD/C1", IndiaToday().AddDays(-20));

        var first = await new PostSupplierCashDiscount_Handler(db, s.Tenant, s.Owner).Handle(Discount(billId, 23.60m, "w3-cd-fixed-1"), default);
        Assert.True(first.IsSuccess, first.Error);
        Assert.False(first.Data!.WithinTerms);
        db.ChangeTracker.Clear();
        Assert.Equal(1156.40m, await OwedAsync(db));

        // Retry with the same key replays; a second cash discount on the same bill is refused.
        var replay = await new PostSupplierCashDiscount_Handler(db, s.Tenant, s.Owner).Handle(Discount(billId, 23.60m, "w3-cd-fixed-1"), default);
        Assert.True(replay.IsSuccess && replay.Data!.IsReplay, replay.Error);
        Assert.Equal(first.Data.CashDiscountId, replay.Data.CashDiscountId);
        var second = await new PostSupplierCashDiscount_Handler(db, s.Tenant, s.Owner).Handle(Discount(billId, 10m), default);
        Assert.Equal(SupplierSettlementErrors.AlreadyDiscounted, second.Code);
        db.ChangeTracker.Clear();
        Assert.Equal(1156.40m, await OwedAsync(db));

        // Two reversals at once on independent sessions: one reverses, the other is refused.
        async Task<string?> ReverseAsync(string key)
        {
            await using var other = new BoutiqueDbContext(options, s.Tenant);
            var r = await new ReverseSupplierCashDiscount_Handler(other, s.Tenant, s.Owner).Handle(new ReverseSupplierCashDiscount_Command
            {
                OperationKey = key, CashDiscountId = first.Data.CashDiscountId, Reason = "Paid late, supplier withdrew the discount",
            }, default);
            return r.IsSuccess ? null : r.Code;
        }
        var results = await Task.WhenAll(ReverseAsync("w3-rev-a"), ReverseAsync("w3-rev-b"));
        Assert.Equal(1, results.Count(r => r is null));
        Assert.Equal(SupplierSettlementErrors.AlreadyReversed, results.Single(r => r is not null));
        Assert.Equal(1180.00m, await OwedAsync(db));
        Assert.Equal(1, await db.SupplierLedgers.AsNoTracking().CountAsync(l => l.MovementType == SupplierLedgerMovementType.CashDiscountReversal));

        // The winning reversal's key replays; a new cash discount is allowed after the reversal.
        var winner = results[0] is null ? "w3-rev-a" : "w3-rev-b";
        Assert.Null(await ReverseAsync(winner));
        Assert.Equal(1180.00m, await OwedAsync(db));
        var again = await new PostSupplierCashDiscount_Handler(db, s.Tenant, s.Owner).Handle(Discount(billId, 20.00m), default);
        Assert.True(again.IsSuccess, again.Error);

        db.ChangeTracker.Clear();
        var view = (await new GetSupplierBillSettlement_Handler(db, s.Tenant)
            .Handle(new GetSupplierBillSettlement_Query { SupplierBillId = billId }, default)).Data!;
        Assert.Equal(1180.00m, view.GrandTotal);   // the bill itself never changes
        Assert.Equal(1160.00m, view.NetOwed);
        Assert.Equal(new[] { "BillPosted", "CashDiscount", "CashDiscountReversal", "CashDiscount" }, view.Ledger.Select(l => l.MovementType).ToArray());
        Assert.Equal(new[] { "Reversed", "Posted" }, view.CashDiscounts.Select(d => d.Status).ToArray());

        // No stock or cost change from cash discounts.
        Assert.Equal(1000m, (await db.InventoryStocks.AsNoTracking().SingleAsync()).TotalCostValue);
    }

    [PostgreSqlC1Fact]
    public async Task Two_cash_discounts_at_once_give_one_and_bad_requests_are_refused()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-cd-race");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var billId = await PostBillAsync(db, s, "SPD/R1", IndiaToday().AddDays(-2));

        async Task<string?> DiscountAsync()
        {
            await using var other = new BoutiqueDbContext(options, s.Tenant);
            var r = await new PostSupplierCashDiscount_Handler(other, s.Tenant, s.Owner).Handle(Discount(billId, 11.80m), default);
            return r.IsSuccess ? null : r.Code;
        }
        var results = await Task.WhenAll(DiscountAsync(), DiscountAsync());
        Assert.Equal(1, results.Count(r => r is null));
        Assert.Equal(SupplierSettlementErrors.AlreadyDiscounted, results.Single(r => r is not null));
        Assert.Equal(1168.20m, await OwedAsync(db));

        var handler = new PostSupplierCashDiscount_Handler(db, s.Tenant, s.Owner);
        var tooMuch = await handler.Handle(Discount(Guid.NewGuid(), 5m), default);
        Assert.Equal(SupplierSettlementErrors.NotFound, tooMuch.Code);
        var noKey = Discount(billId, 5m);
        noKey.OperationKey = null;
        Assert.Equal(SupplierSettlementErrors.Invalid, (await handler.Handle(noKey, default)).Code);
        var early = Discount(billId, 5m);
        early.DiscountDate = IndiaToday().AddDays(-3);   // before the bill date
        Assert.Equal(SupplierSettlementErrors.Invalid, (await handler.Handle(early, default)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(1168.20m, await OwedAsync(db));
        Assert.Null((await new GetSupplierBillSettlement_Handler(db, s.Tenant)
            .Handle(new GetSupplierBillSettlement_Query { SupplierBillId = billId }, default)).Data!.DueDate);   // no terms recorded
    }
}
