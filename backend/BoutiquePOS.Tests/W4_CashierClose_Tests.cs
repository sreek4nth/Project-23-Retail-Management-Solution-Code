using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Application.Features.DayBook;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Finance;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W4 slice 5 (CTL-04, CTL-06, ADM-11, ENG-15, OPS-07; check W4-05). Cashier session close and payment states:
//   - a note-by-note count must add up to the counted cash and use real notes/coins; it is kept with the close and
//     shown on the DayBook; when the shop's setting says "required" a close without it is refused (default optional);
//   - UPI/card payments are "Recorded" (the cashier's record, not a provider verification) until an owner/manager
//     marks them Matched (statement reference, used once) or Exception (note); every check is kept;
//   - the UPI payee setting accepts only a UPI ID form and is empty (not shown) by default.
// SYNTHETIC entities, shops, people, references and amounts only.
public class W4_CashierClose_Tests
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

    private sealed record Seeded(TenantContext Tenant, As Owner, As Manager, As Cashier, Guid ShopA, Guid ShopB, Guid CustomerId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static DateOnly Today => BusinessDayResolver.GetBusinessDate(DateTime.UtcNow, new ShopConfiguration());

    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        var manager = new As(Guid.NewGuid(), "StoreManager");
        var cashier = new As(Guid.NewGuid(), "Cashier");
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.AddRange(
            new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true },
            new User { Id = manager.UserId, TenantId = tid, Email = $"manager-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Manager", Role = UserRole.StoreManager, IsActive = true },
            new User { Id = cashier.UserId, TenantId = tid, Email = $"cashier-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Cashier", Role = UserRole.Cashier, IsActive = true });
        var a = new LegalEntity { TenantId = tid, Name = "Synthetic Paints A Pvt Ltd" };
        var b = new LegalEntity { TenantId = tid, Name = "Synthetic Paints B Traders" };
        var shopA = new Shop { TenantId = tid, LegalEntityId = a.Id, Code = "C1", Name = "Synthetic main shop" };
        var shopB = new Shop { TenantId = tid, LegalEntityId = b.Id, Code = "C2", Name = "Synthetic second shop" };
        db.LegalEntities.AddRange(a, b);
        db.Shops.AddRange(shopA, shopB);
        db.UserShopGrants.AddRange(
            new UserShopGrant { TenantId = tid, UserId = manager.UserId, ShopId = shopA.Id, Capability = ShopCapability.View, GrantedByUserId = owner.UserId },
            new UserShopGrant { TenantId = tid, UserId = cashier.UserId, ShopId = shopA.Id, Capability = ShopCapability.Sell, GrantedByUserId = owner.UserId });
        var customer = new Customer { TenantId = tid, Name = "Synthetic painter", MobileNumber = "9" + Guid.NewGuid().ToString("N")[..9], IsActive = true };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, manager, cashier, shopA.Id, shopB.Id, customer.Id);
    }

    private static async Task<Shift> OpenShiftAsync(BoutiqueDbContext db, Seeded s, decimal openingFloat)
    {
        var shift = new Shift
        {
            TenantId = s.Tenant.TenantId, StoreId = Guid.NewGuid(), ShopId = s.ShopA, CashierUserId = s.Cashier.UserId,
            OpenedByUserId = s.Cashier.UserId, OpenedAt = DateTime.UtcNow, BusinessDate = Today, OpeningFloat = openingFloat, Status = ShiftStatus.Open,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift;
    }

    private static List<Guid> AddSale(BoutiqueDbContext db, Guid tenantId, Guid cashierId, Guid? shiftId, Guid shopId, params (PaymentMode Mode, decimal Amount, string? Ref)[] tenders)
    {
        var total = tenders.Sum(t => t.Amount);
        var sale = new Sale { TenantId = tenantId, CashierUserId = cashierId, ShiftId = shiftId, ShopId = shopId, SubTotal = total, TaxableTotal = total, GrandTotal = total };
        var payment = new Payment { TenantId = tenantId, SaleId = sale.Id, TotalAmount = total };
        db.Sales.Add(sale);
        db.Payments.Add(payment);
        var ids = new List<Guid>();
        foreach (var t in tenders)
        {
            var split = new PaymentSplit { TenantId = tenantId, PaymentId = payment.Id, PaymentMode = t.Mode, Amount = t.Amount, ReferenceNumber = t.Ref };
            db.PaymentSplits.Add(split);
            ids.Add(split.Id);
        }
        return ids;
    }

    private static Task<BoutiquePOS.Application.Common.Result<CloseShift_Response>> CloseAsync(BoutiqueDbContext db, Seeded s, Guid shiftId, decimal counted, params (int Value, int Count)[] notes)
    {
        db.ChangeTracker.Clear();
        return new CloseShift_Handler(db, s.Tenant, s.Cashier, new NoAudit(), new DailyReconciliationService(db, s.Tenant)).Handle(new CloseShift_Command
        {
            ShiftId = shiftId, CountedCash = counted, VarianceReason = "Synthetic count",
            Denominations = notes.Length == 0 ? null : notes.Select(n => new DenominationCount { Value = n.Value, Count = n.Count }).ToList(),
        }, default);
    }

    [PostgreSqlC1Fact]
    public async Task A_note_by_note_count_must_add_up_and_is_kept_with_the_close()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-5-count");
        var tid = s.Tenant.TenantId;
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var shift = await OpenShiftAsync(db, s, 1000m);
        AddSale(db, tid, s.Cashier.UserId, shift.Id, s.ShopA, (PaymentMode.Cash, 475m, null));
        await db.SaveChangesAsync();

        // Notes that do not add up to the counted cash, or a note that does not exist: refused, shift stays open.
        var wrongTotal = await CloseAsync(db, s, shift.Id, 1475m, (500, 2), (200, 2), (50, 1), (10, 2));
        Assert.Equal("denomination_mismatch", wrongTotal.Code);
        var badNote = await CloseAsync(db, s, shift.Id, 1475m, (500, 2), (200, 2), (3, 25));
        Assert.Equal("denomination_mismatch", badNote.Code);

        // The shop now requires a count: a close with a total only is refused.
        db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "cash.denomination_count", Level = ConfigLevel.Shop, ScopeId = s.ShopA, Value = "required", Version = 1, IsCurrent = true, ChangedByUserId = s.Owner.UserId });
        await db.SaveChangesAsync();
        var totalOnly = await CloseAsync(db, s, shift.Id, 1475m);
        Assert.Equal("denominations_required", totalOnly.Code);
        db.ChangeTracker.Clear();
        Assert.Equal(ShiftStatus.Open, (await db.Shifts.AsNoTracking().SingleAsync(x => x.Id == shift.Id)).Status);

        // 2x500 + 2x200 + 1x50 + 1x20 + 1x5 = 1475 = expected: closed, count kept.
        var ok = await CloseAsync(db, s, shift.Id, 1475m, (500, 2), (200, 2), (100, 0), (50, 1), (20, 1), (5, 1));
        Assert.True(ok.IsSuccess, ok.Error);
        Assert.Equal(1475m, ok.Data!.ExpectedCash);
        Assert.Equal(0m, ok.Data.Variance);
        Assert.Equal(new[] { 500, 200, 50, 20, 5 }, ok.Data.Denominations!.Select(d => d.Value).ToArray());   // zero lines dropped

        db.ChangeTracker.Clear();
        var stored = CashCount.FromJson((await db.ShiftCloses.AsNoTracking().SingleAsync(c => c.ShiftId == shift.Id)).DenominationsJson);
        Assert.Equal(1475m, stored!.Sum(d => (decimal)d.Value * d.Count));
        var book = await new GetDayBook_Handler(db, s.Tenant, s.Manager).Handle(new GetDayBook_Query { ShopId = s.ShopA, BusinessDate = Today }, default);
        Assert.True(book.IsSuccess, book.Error);
        Assert.Equal(5, Assert.Single(book.Data!.Shifts).Denominations!.Count);
    }

    [PostgreSqlC1Fact]
    public async Task Upi_and_card_payments_stay_recorded_until_checked_and_a_statement_reference_matches_once()
    {
        var options = Options();
        var s = await SeedAsync(options, "w4-5-tenders");
        var tid = s.Tenant.TenantId;
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var shift = await OpenShiftAsync(db, s, 0m);
        var a = AddSale(db, tid, s.Cashier.UserId, shift.Id, s.ShopA, (PaymentMode.UPI, 300m, "UPI-SYN-1"), (PaymentMode.Card, 200m, "CARD-SYN-1"), (PaymentMode.Cash, 100m, null));
        var b = AddSale(db, tid, Guid.NewGuid(), null, s.ShopB, (PaymentMode.UPI, 999m, "UPI-SYN-B"));
        var collection = new CustomerCollection { TenantId = tid, CustomerId = s.CustomerId, CollectedByUserId = s.Cashier.UserId, Amount = 50m, UnappliedAmount = 50m, PaymentMode = PaymentMode.UPI, ReferenceNumber = "UPI-SYN-2", ShopId = s.ShopA };
        db.CustomerCollections.Add(collection);
        await db.SaveChangesAsync();
        var (upi, card, cash) = (a[0], a[1], a[2]);

        db.ChangeTracker.Clear();
        var list = await new GetTenders_Handler(db, s.Tenant, s.Manager).Handle(new GetTenders_Query { ShopId = s.ShopA, BusinessDate = Today }, default);
        Assert.True(list.IsSuccess, list.Error);
        Assert.Equal(3, list.Data!.Items.Count);                               // shop B's UPI and the cash split are not listed
        Assert.All(list.Data.Items, i => Assert.Equal("Recorded", i.State));
        Assert.Equal((3, 550m), (list.Data.Totals.Single(t => t.State == "Recorded").Count, list.Data.Totals.Single(t => t.State == "Recorded").Amount));

        Task<BoutiquePOS.Application.Common.Result<TenderItem>> Check(As who, string type, Guid id, string state, string? reference = null, string? note = null)
        {
            db.ChangeTracker.Clear();
            return new CheckTender_Handler(db, s.Tenant, who, new NoAudit()).Handle(new CheckTender_Command { SourceType = type, SourceId = id, State = state, SettlementReference = reference, Note = note }, default);
        }

        Assert.Equal(DayBookErrors.Forbidden, (await Check(s.Cashier, TenderSources.SaleTender, upi, "Matched", "STMT-SYN-1")).Code);
        Assert.Equal(TenderErrors.Invalid, (await Check(s.Manager, TenderSources.SaleTender, upi, "Matched")).Code);
        Assert.Equal(TenderErrors.Invalid, (await Check(s.Manager, TenderSources.SaleTender, cash, "Matched", "STMT-SYN-9")).Code);
        Assert.Equal(DayBookErrors.ShopNotAllowed, (await Check(s.Manager, TenderSources.SaleTender, b[0], "Matched", "STMT-SYN-9")).Code);

        var matched = await Check(s.Manager, TenderSources.SaleTender, upi, "Matched", "STMT-SYN-1");
        Assert.True(matched.IsSuccess, matched.Error);
        Assert.Equal(TenderErrors.ReferenceUsed, (await Check(s.Manager, TenderSources.SaleTender, card, "Matched", "stmt-syn-1")).Code);
        Assert.Equal(TenderErrors.Unchanged, (await Check(s.Manager, TenderSources.SaleTender, upi, "Matched", "STMT-SYN-1")).Code);

        Assert.Equal(TenderErrors.Invalid, (await Check(s.Manager, TenderSources.Collection, collection.Id, "Exception")).Code);
        Assert.True((await Check(s.Manager, TenderSources.Collection, collection.Id, "Exception", note: "Not on the statement yet")).IsSuccess);
        Assert.True((await Check(s.Owner, TenderSources.Collection, collection.Id, "Matched", "STMT-SYN-2")).IsSuccess);

        db.ChangeTracker.Clear();
        var history = await db.TenderChecks.AsNoTracking().Where(t => t.SourceId == collection.Id).OrderBy(t => t.CheckedAt).ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.False(history[0].IsCurrent);
        Assert.Equal(TenderCheckState.Exception, history[0].State);
        Assert.True(history[1].IsCurrent);
        Assert.Equal(history[0].Id, history[1].SupersedesCheckId);

        var book = await new GetDayBook_Handler(db, s.Tenant, s.Manager).Handle(new GetDayBook_Query { ShopId = s.ShopA, BusinessDate = Today }, default);
        Assert.True(book.IsSuccess, book.Error);
        var totals = book.Data!.Tenders.ToDictionary(t => t.State);
        Assert.Equal((2, 350m), (totals["Matched"].Count, totals["Matched"].Amount));
        Assert.Equal((1, 200m), (totals["Recorded"].Count, totals["Recorded"].Amount));
        Assert.Equal(0, totals["Exception"].Count);
    }

    [PostgreSqlC1Fact]
    public async Task The_upi_payee_and_count_settings_default_to_todays_behaviour_and_a_shop_value_wins()
    {
        var vpa = SettingRegistry.Default.Find("payments.upi_payee_vpa")!;
        Assert.Equal("", vpa.DefaultValue);                                    // nothing shown until the owner sets it
        Assert.NotNull(vpa.Normalize("not a upi id").Error);
        Assert.Null(vpa.Normalize("syntheticshop@okbank").Error);
        Assert.Null(vpa.Normalize("").Error);
        Assert.Equal("optional", SettingRegistry.Default.Find("cash.denomination_count")!.DefaultValue);

        var options = Options();
        var s = await SeedAsync(options, "w4-5-settings");
        var tid = s.Tenant.TenantId;
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        db.ConfigurationValues.AddRange(
            new ConfigurationValue { TenantId = tid, Key = "payments.upi_payee_vpa", Level = ConfigLevel.Group, ScopeId = Guid.Empty, Value = "group@bank", Version = 1, IsCurrent = true, ChangedByUserId = s.Owner.UserId },
            new ConfigurationValue { TenantId = tid, Key = "payments.upi_payee_vpa", Level = ConfigLevel.Shop, ScopeId = s.ShopA, Value = "shopa@bank", Version = 1, IsCurrent = true, ChangedByUserId = s.Owner.UserId });
        await db.SaveChangesAsync();
        Assert.Equal("shopa@bank", await ShopSettings.ValueAsync(db, tid, s.ShopA, "payments.upi_payee_vpa", default));
        Assert.Equal("group@bank", await ShopSettings.ValueAsync(db, tid, s.ShopB, "payments.upi_payee_vpa", default));
        Assert.Equal("optional", await ShopSettings.ValueAsync(db, tid, s.ShopA, "cash.denomination_count", default));
    }
}
