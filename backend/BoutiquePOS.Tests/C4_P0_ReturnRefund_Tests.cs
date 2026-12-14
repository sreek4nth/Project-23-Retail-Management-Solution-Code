// C4 P0 corrections - regression tests for the 18 Nov 2026 review items:
//   P0-1  return/refund amount from the ORIGINAL POSTED sale-line allocation
//   P0-2  duplicate SaleItemId rows in one return request validated in aggregate
//   P0-3  multi-line return: one RefundTransaction per reservation, each settles once
//   P0-4  settled amount bounded to the reservation; legacy whole-return refund blocked
//   P0-5  server-enforced cashier return limit with a single-use manager token
//
// Pure allocator tests are plain [Fact]. Database tests use [PostgreSqlC1Fact] and the
// outer-transaction rollback pattern (no residue) against boutiquepos_c1.

using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Approvals.RequestReturnLimitToken;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Application.Features.Returns.RecordRefund;
using BoutiquePOS.Application.Features.Returns.SettleRefund;
using BoutiquePOS.Application.Features.Returns.SettleReturnRefunds;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class C4_P0_ReturnRefund_Tests
{
    // ------------------------------------------------------------------
    // Pure allocator tests (P0-1)
    // ------------------------------------------------------------------

    [Fact]
    public void Allocator_GoldenDay_OneOfThreeAt100Plus18Percent_Refunds118()
    {
        var line = new ReturnAllocator.PostedLine(3m, 300.00m, 54.00m);
        var a = ReturnAllocator.Allocate(line, ReturnAllocator.PriorReturns.None, 1m);
        Assert.Equal(100.00m, a.TaxableAmount);
        Assert.Equal(18.00m, a.GstAmount);
        Assert.Equal(118.00m, a.RefundAmount);
    }

    [Fact]
    public void Allocator_UnitByUnitFullReturn_SumsExactlyToPostedLine()
    {
        // Awkward posted values that do not divide evenly by 3.
        var line = new ReturnAllocator.PostedLine(3m, 254.24m, 45.77m);
        var prior = ReturnAllocator.PriorReturns.None;
        decimal taxable = 0m, gst = 0m;
        for (var i = 0; i < 3; i++)
        {
            var a = ReturnAllocator.Allocate(line, prior, 1m);
            taxable += a.TaxableAmount; gst += a.GstAmount;
            prior = new ReturnAllocator.PriorReturns(
                prior.Quantity + 1m, prior.TaxableAmount + a.TaxableAmount, prior.GstAmount + a.GstAmount);
        }
        Assert.Equal(254.24m, taxable);
        Assert.Equal(45.77m, gst);
    }

    [Fact]
    public void Allocator_IsPathIndependent_TwoThenOne_Equals_OneOneOne()
    {
        var line = new ReturnAllocator.PostedLine(3m, 100.00m, 18.01m);

        var a1 = ReturnAllocator.Allocate(line, ReturnAllocator.PriorReturns.None, 2m);
        var a2 = ReturnAllocator.Allocate(line, new(2m, a1.TaxableAmount, a1.GstAmount), 1m);

        var b1 = ReturnAllocator.Allocate(line, ReturnAllocator.PriorReturns.None, 1m);
        var b2 = ReturnAllocator.Allocate(line, new(1m, b1.TaxableAmount, b1.GstAmount), 1m);
        var b3 = ReturnAllocator.Allocate(line,
            new(2m, b1.TaxableAmount + b2.TaxableAmount, b1.GstAmount + b2.GstAmount), 1m);

        // After two units, both paths have allocated the same cumulative amount ...
        Assert.Equal(a1.RefundAmount, b1.RefundAmount + b2.RefundAmount);
        // ... and the full line totals agree exactly.
        Assert.Equal(a1.RefundAmount + a2.RefundAmount, b1.RefundAmount + b2.RefundAmount + b3.RefundAmount);
        Assert.Equal(118.01m, a1.RefundAmount + a2.RefundAmount);
    }

    [Fact]
    public void Allocator_DiscountedInclusiveLine_UsesPostedValuesNotUnitPrice()
    {
        // 3 x 118 inclusive @18%, 10% line discount, then 50 off the invoice.
        var variant = Guid.NewGuid();
        var calc = SaleCalculator.CalculateSale(
            new List<SaleCalculator.SaleLineCalcInput>
            {
                new(variant, 3m, 118m, 18m, true, DiscountType.Percentage, 10m)
            },
            DiscountType.Fixed, 50m);
        var posted = calc.Lines.Single();

        var a = ReturnAllocator.Allocate(
            new ReturnAllocator.PostedLine(3m, posted.TaxableAmount, posted.GstAmount),
            ReturnAllocator.PriorReturns.None, 1m);

        // 1 x UnitPrice would be 118.00 - the customer paid far less.
        Assert.NotEqual(118.00m, a.RefundAmount);
        Assert.Equal(ReturnAllocator.Round(posted.TaxableAmount / 3m), a.TaxableAmount);
        Assert.Equal(ReturnAllocator.Round(posted.GstAmount / 3m), a.GstAmount);
    }

    [Fact]
    public void Allocator_RejectsCumulativeAboveSold()
    {
        var line = new ReturnAllocator.PostedLine(3m, 300m, 54m);
        Assert.Throws<InvalidOperationException>(() =>
            ReturnAllocator.Allocate(line, new(2m, 200m, 36m), 2m));
    }

    // ------------------------------------------------------------------
    // Database fixtures
    // ------------------------------------------------------------------

    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private record SeedLine(decimal Quantity, decimal UnitPrice, decimal GstRate, bool TaxInclusive = false,
                            DiscountType? LineDiscountType = null, decimal? LineDiscountValue = null);

    private static string GetCs()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        var b = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(string.Equals("boutiquepos_c1", b.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return cs!;
    }

    private static TenantContext NewTenant(Guid tid)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "c4-p0-" + tid.ToString("N")[..8]);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, TenantContext tenant)
        => new(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);

    private static IMediator BuildMediator(BoutiqueDbContext db, TenantContext tenant, ICurrentUserContext user)
    {
        TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId).GetAwaiter().GetResult(); // C4 P0-6
        var services = new ServiceCollection();
        services.AddSingleton<IAppDbContext>(db);
        services.AddSingleton<ITenantContext>(tenant);
        services.AddSingleton<ICurrentUserContext>(user);
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<SettleRefund_Handler>());
        services.AddScoped<IStoreCreditService, StoreCreditService>();
        services.AddScoped<IRefundReservationAttemptTracker>(_ => new RefundReservationAttemptTracker(db.Database.GetConnectionString()!));
        return services.BuildServiceProvider().GetRequiredService<IMediator>();
    }

    /// <summary>Seeds a posted sale whose line values come from the authoritative SaleCalculator.</summary>
    private static async Task<(Guid SaleId, List<Guid> SaleItemIds, SaleCalculator.SaleCalculationResult Calc)>
        SeedPostedSale(BoutiqueDbContext db, Guid tid, IReadOnlyList<SeedLine> lines,
                       DiscountType? invoiceDiscountType = null, decimal? invoiceDiscountValue = null)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var category = new Domain.Entities.Catalog.Category { TenantId = tid, Name = "P0Cat-" + suffix };
        db.Categories.Add(category);

        var variants = new List<Domain.Entities.Catalog.ProductVariant>();
        for (var i = 0; i < lines.Count; i++)
        {
            var product = new Domain.Entities.Catalog.Product
            {
                TenantId = tid, Name = $"P0Prod-{suffix}-{i}", ProductCode = $"P0-{suffix}-{i}",
                CategoryId = category.Id, GstRate = lines[i].GstRate, IsActive = true
            };
            var variant = new Domain.Entities.Catalog.ProductVariant
            {
                TenantId = tid, ProductId = product.Id, Sku = $"P0-SKU-{suffix}-{i}",
                SellingPrice = lines[i].UnitPrice, IsActive = true
            };
            db.Products.Add(product);
            db.ProductVariants.Add(variant);
            db.InventoryStocks.Add(new InventoryStock
            {
                TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = 10m,
                AverageCost = 60m, TotalCostValue = 600m, LastUpdatedAt = DateTime.UtcNow
            });
            variants.Add(variant);
        }

        var calc = SaleCalculator.CalculateSale(
            lines.Select((l, i) => new SaleCalculator.SaleLineCalcInput(
                variants[i].Id, l.Quantity, l.UnitPrice, l.GstRate, l.TaxInclusive,
                l.LineDiscountType, l.LineDiscountValue)).ToList(),
            invoiceDiscountType, invoiceDiscountValue);

        var sale = new Sale
        {
            TenantId = tid, CashierUserId = Guid.NewGuid(),
            SubTotal = calc.SubTotal, ItemDiscountTotal = calc.ItemDiscountTotal,
            InvoiceDiscountType = invoiceDiscountType, InvoiceDiscountValue = invoiceDiscountValue,
            InvoiceDiscountAmount = calc.InvoiceDiscountAmount,
            TaxableTotal = calc.TaxableTotal, GstTotal = calc.GstTotal, GrandTotal = calc.GrandTotal
        };
        db.Sales.Add(sale);

        var ids = new List<Guid>();
        for (var i = 0; i < lines.Count; i++)
        {
            var r = calc.Lines[i];
            var item = new SaleItem
            {
                TenantId = tid, SaleId = sale.Id, ProductVariantId = variants[i].Id,
                Quantity = lines[i].Quantity, UnitPrice = lines[i].UnitPrice,
                LineDiscountType = lines[i].LineDiscountType, LineDiscountValue = lines[i].LineDiscountValue,
                LineDiscountAmount = r.LineDiscountAmount,
                GstRate = lines[i].GstRate, TaxInclusiveSnapshot = lines[i].TaxInclusive,
                TaxableAmount = r.TaxableAmount, GstAmount = r.GstAmount, LineTotal = r.LineTotal,
                UnitCostSnapshot = 60m, SkuSnapshot = variants[i].Sku
            };
            db.SaleItems.Add(item);
            ids.Add(item.Id);
        }

        await db.SaveChangesAsync();
        return (sale.Id, ids, calc);
    }

    private static ProcessReturn_Command ReturnCmd(Guid saleId, params (Guid SaleItemId, decimal Qty)[] items) => new()
    {
        OriginalSaleId = saleId,
        ReturnReason = "C4 P0 regression",
        Items = items.Select(i => new ReturnItemInput { SaleItemId = i.SaleItemId, ReturnQuantity = i.Qty }).ToList()
    };

    // ------------------------------------------------------------------
    // P0-1
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task P0_1_GoldenDayLine_ReturnOne_PersistsRefund118_WithTaxSplit()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(3m, 100m, 18m) });
        var res = await new ProcessReturn_Handler(db, tenant, new TestUserContext())
            .Handle(ReturnCmd(saleId, (ids[0], 1m)), CancellationToken.None);
        Assert.True(res.IsSuccess, res.Error);
        Assert.Equal(118.00m, res.Data!.TotalRefundableAmount);

        db.ChangeTracker.Clear();
        var item = await db.SaleReturnItems.SingleAsync(i => i.SaleReturnId == res.Data.SaleReturnId);
        Assert.Equal(118.00m, item.LineTotal);
        Assert.Equal(100.00m, item.TaxableAmountSnapshot);
        Assert.Equal(18.00m, item.GstAmountSnapshot);
        var reservation = await db.RefundReservations.SingleAsync(r => r.SaleReturnItemId == item.Id);
        Assert.Equal(118.00m, reservation.ReservedAmount);
        var header = await db.SaleReturns.SingleAsync(r => r.Id == res.Data.SaleReturnId);
        Assert.Equal(118.00m, header.TotalRefundableAmount);
    }

    [PostgreSqlC1Fact]
    public async Task P0_1_DiscountedInclusiveSale_FullReturnInThreeSteps_EqualsPostedLineExactly()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (saleId, ids, calc) = await SeedPostedSale(db, tid,
            new[]
            {
                new SeedLine(3m, 118m, 18m, true, DiscountType.Percentage, 10m),
                new SeedLine(2m, 105m, 5m)
            },
            DiscountType.Fixed, 37m);

        var handler = new ProcessReturn_Handler(db, tenant, new TestUserContext());
        decimal refunded = 0m;
        foreach (var _ in Enumerable.Range(0, 3))
        {
            var r = await handler.Handle(ReturnCmd(saleId, (ids[0], 1m)), CancellationToken.None);
            Assert.True(r.IsSuccess, r.Error);
            refunded += r.Data!.TotalRefundableAmount;
            db.ChangeTracker.Clear();
        }

        var posted = calc.Lines[0];
        Assert.Equal(posted.LineTotal, refunded);
        Assert.NotEqual(3m * 118m, refunded);

        var snaps = await db.SaleReturnItems.Where(i => i.OriginalSaleItemId == ids[0]).ToListAsync();
        Assert.Equal(posted.TaxableAmount, snaps.Sum(s => s.TaxableAmountSnapshot!.Value));
        Assert.Equal(posted.GstAmount, snaps.Sum(s => s.GstAmountSnapshot!.Value));

        // Historic invoice snapshot untouched.
        var saleItem = await db.SaleItems.AsNoTracking().SingleAsync(i => i.Id == ids[0]);
        Assert.Equal(posted.LineTotal, saleItem.LineTotal);
        Assert.Equal(posted.TaxableAmount, saleItem.TaxableAmount);
    }

    // ------------------------------------------------------------------
    // P0-2
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task P0_2_TwoRowsForSameItem_SummingAboveSold_Rejected_NothingPersisted()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(3m, 100m, 18m) });
        var res = await new ProcessReturn_Handler(db, tenant, new TestUserContext())
            .Handle(ReturnCmd(saleId, (ids[0], 2m), (ids[0], 2m)), CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Contains("Maximum returnable quantity is 3", res.Error);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.SaleReturnItems.CountAsync(i => i.OriginalSaleItemId == ids[0]));
        Assert.Equal(0, await db.RefundReservations.CountAsync());
    }

    [PostgreSqlC1Fact]
    public async Task P0_2_TwoRowsForSameItem_WithinSold_ConsolidatedIntoOneLineAndOneReservation()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(3m, 100m, 18m) });
        var res = await new ProcessReturn_Handler(db, tenant, new TestUserContext())
            .Handle(ReturnCmd(saleId, (ids[0], 1m), (ids[0], 1m)), CancellationToken.None);
        Assert.True(res.IsSuccess, res.Error);

        db.ChangeTracker.Clear();
        var item = await db.SaleReturnItems.SingleAsync(i => i.OriginalSaleItemId == ids[0]);
        Assert.Equal(2m, item.ReturnQuantity);
        Assert.Equal(236.00m, item.LineTotal);
        Assert.Equal(1, await db.RefundReservations.CountAsync(r => r.SaleReturnItemId == item.Id));

        // A later single unit is still allowed; a further one is not.
        var third = await new ProcessReturn_Handler(db, tenant, new TestUserContext())
            .Handle(ReturnCmd(saleId, (ids[0], 1m)), CancellationToken.None);
        Assert.True(third.IsSuccess, third.Error);
        db.ChangeTracker.Clear();
        var fourth = await new ProcessReturn_Handler(db, tenant, new TestUserContext())
            .Handle(ReturnCmd(saleId, (ids[0], 1m)), CancellationToken.None);
        Assert.False(fourth.IsSuccess);
    }

    // ------------------------------------------------------------------
    // P0-3 / P0-4
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task P0_3_TwoLineReturn_SettleAll_OneRefundPerReservation_TotalsReconcile()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (saleId, ids, _) = await SeedPostedSale(db, tid,
            new[] { new SeedLine(3m, 100m, 18m), new SeedLine(2m, 50m, 5m) });
        var ret = await new ProcessReturn_Handler(db, tenant, user)
            .Handle(ReturnCmd(saleId, (ids[0], 1m), (ids[1], 2m)), CancellationToken.None);
        Assert.True(ret.IsSuccess, ret.Error);
        Assert.Equal(118.00m + 105.00m, ret.Data!.TotalRefundableAmount);

        // C4 corrective (30 Nov 2026): commit the fixture transaction now that the
        // return and its reservations have been created and verified, so the
        // independent Npgsql connection RefundReservationAttemptTracker opens for
        // MarkAttemptStartedAsync can actually see this reservation under READ
        // COMMITTED. Leaving tx open past this point is what caused this test to
        // fail with "Refund reservation is already being settled or is no longer
        // Pending." once the attempt tracker's result started being enforced.
        await tx.CommitAsync();

        var settleAll = new SettleReturnRefunds_Handler(db, tenant, mediator, new RefundReservationAttemptTracker(cs));
        var s = await settleAll.Handle(new SettleReturnRefunds_Command
        {
            SaleReturnId = ret.Data.SaleReturnId, RefundMode = PaymentMode.Cash
        }, CancellationToken.None);
        Assert.True(s.IsSuccess, s.Error);
        Assert.Equal(2, s.Data!.SettledCount);
        Assert.Equal(223.00m, s.Data.SettledAmount);
        Assert.Equal(ReturnStatus.Completed, s.Data.UpdatedStatus);

        db.ChangeTracker.Clear();
        var refunds = await db.RefundTransactions.Where(t => t.SaleReturnId == ret.Data.SaleReturnId).ToListAsync();
        Assert.Equal(2, refunds.Count);
        Assert.All(refunds, t => Assert.NotNull(t.RefundReservationId));
        Assert.Equal(2, refunds.Select(t => t.RefundReservationId).Distinct().Count());
        Assert.Equal(223.00m, refunds.Sum(t => t.RefundAmount));

        // Repeat: nothing left to settle, no new rows.
        var again = await settleAll.Handle(new SettleReturnRefunds_Command
        {
            SaleReturnId = ret.Data.SaleReturnId, RefundMode = PaymentMode.Cash
        }, CancellationToken.None);
        Assert.False(again.IsSuccess);
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.RefundTransactions.CountAsync(t => t.SaleReturnId == ret.Data.SaleReturnId));
    }

    [PostgreSqlC1Fact]
    public async Task P0_4_SettleRefund_AmountAboveOrBelowReserved_Rejected_ReservationUnchanged()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        var mediator = BuildMediator(db, tenant, user);

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(3m, 100m, 18m) });
        var ret = await new ProcessReturn_Handler(db, tenant, user)
            .Handle(ReturnCmd(saleId, (ids[0], 1m)), CancellationToken.None);
        Assert.True(ret.IsSuccess, ret.Error);
        db.ChangeTracker.Clear();
        var reservation = await db.RefundReservations.SingleAsync();

        // C4 corrective (30 Nov 2026): commit the fixture transaction now that the
        // reservation has been created and verified, so the independent Npgsql
        // connection RefundReservationAttemptTracker opens for MarkAttemptStartedAsync
        // can actually see this reservation under READ COMMITTED.
        await tx.CommitAsync();

        var settle = new SettleRefund_Handler(db, tenant, user, mediator, new RefundReservationAttemptTracker(cs));
        foreach (var amount in new[] { 500.00m, 117.99m, 118.01m })
        {
            var r = await settle.Handle(new SettleRefund_Command
            {
                RefundReservationId = reservation.Id, RefundMode = PaymentMode.Cash, RefundAmount = amount
            }, CancellationToken.None);
            Assert.False(r.IsSuccess);
            Assert.Contains("must equal the reserved amount", r.Error);
        }

        db.ChangeTracker.Clear();
        Assert.Equal(RefundReservationState.Pending, (await db.RefundReservations.SingleAsync()).State);
        Assert.Equal(0, await db.RefundTransactions.CountAsync());

        var ok = await settle.Handle(new SettleRefund_Command
        {
            RefundReservationId = reservation.Id, RefundMode = PaymentMode.Cash, RefundAmount = 118.00m
        }, CancellationToken.None);
        Assert.True(ok.IsSuccess, ok.Error);
        Assert.Equal(118.00m, ok.Data!.RefundAmount);
    }

    [PostgreSqlC1Fact]
    public async Task P0_4_LegacyWholeReturnRefund_OnReturnWithReservations_Rejected()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(3m, 100m, 18m) });
        var ret = await new ProcessReturn_Handler(db, tenant, user)
            .Handle(ReturnCmd(saleId, (ids[0], 1m)), CancellationToken.None);
        Assert.True(ret.IsSuccess, ret.Error);
        db.ChangeTracker.Clear();

        var mediator = BuildMediator(db, tenant, user);
        var legacy = await mediator.Send(new RecordRefund_Command
        {
            SaleReturnId = ret.Data!.SaleReturnId, RefundMode = PaymentMode.Cash, RefundAmount = 118.00m
        }, CancellationToken.None);
        Assert.False(legacy.IsSuccess);
        Assert.Equal("use_reservation_settlement", legacy.Code);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.RefundTransactions.CountAsync());
    }

    // ------------------------------------------------------------------
    // P0-5
    // ------------------------------------------------------------------

    private static async Task<ApprovalToken> IssueReturnToken(
        BoutiqueDbContext db, Guid tid, Guid cashierId, Guid saleId,
        (Guid SaleItemId, decimal Qty)[] lines, decimal total, DateTime? expiresAt = null)
    {
        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId = tid, CashierUserId = cashierId, ManagerUserId = Guid.NewGuid(),
            Purpose = ApprovalPurpose.ReturnLimitException,
            ReferenceEntityType = null, ReferenceEntityId = null, // as issued by RequestReturnLimitToken
            IssuedAt = now, ExpiresAt = expiresAt ?? now.AddSeconds(60),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeReturnLimitHash(
                saleId, lines.Select(l => (l.SaleItemId, l.Qty)), total)
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();
        return token;
    }

    [PostgreSqlC1Fact]
    public async Task P0_5_Cashier_AboveLimit_NoToken_Denied_NothingPersisted()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var cashier = new TestUserContext { Role = "Cashier" };

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(20m, 100m, 18m) });
        // 9 units -> 900 + 162 = 1062.00 > 1000.00
        var res = await new ProcessReturn_Handler(db, tenant, cashier)
            .Handle(ReturnCmd(saleId, (ids[0], 9m)), CancellationToken.None);

        Assert.False(res.IsSuccess);
        Assert.Equal(ReturnErrorCodes.ApprovalRequired, res.Code);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.SaleReturns.CountAsync());
    }

    [PostgreSqlC1Fact]
    public async Task P0_5_Cashier_AtLimit_Allowed_Without_Token()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var cashier = new TestUserContext { Role = "Cashier" };

        // 10 x 100 exclusive, 0% GST -> exactly 1000.00 (the limit is inclusive).
        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(10m, 100m, 0m) });
        var res = await new ProcessReturn_Handler(db, tenant, cashier)
            .Handle(ReturnCmd(saleId, (ids[0], 10m)), CancellationToken.None);
        Assert.True(res.IsSuccess, res.Error);
        Assert.Equal(1000.00m, res.Data!.TotalRefundableAmount);
    }

    [PostgreSqlC1Fact]
    public async Task P0_5_Cashier_ValidToken_Succeeds_TokenConsumedAndLinked_ReuseDenied()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var cashier = new TestUserContext { Role = "Cashier" };

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(20m, 100m, 18m) });
        var lines = new[] { (ids[0], 9m) };
        var token = await IssueReturnToken(db, tid, cashier.UserId, saleId, lines, 1062.00m);

        var cmd = ReturnCmd(saleId, lines);
        cmd.ReturnApprovalTokenId = token.Id;
        var first = await new ProcessReturn_Handler(db, tenant, cashier).Handle(cmd, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        db.ChangeTracker.Clear();
        var stored = await db.ApprovalTokens.SingleAsync(t => t.Id == token.Id);
        Assert.NotNull(stored.ConsumedAt);
        Assert.Equal(first.Data!.SaleReturnId, stored.ReferenceEntityId);
        var header = await db.SaleReturns.SingleAsync(r => r.Id == first.Data.SaleReturnId);
        Assert.Equal(token.Id, header.ReturnApprovalTokenId);

        // Same payload again (the next 9 units are also 1062.00) with the same token -> denied.
        var cmd2 = ReturnCmd(saleId, lines);
        cmd2.ReturnApprovalTokenId = token.Id;
        var second = await new ProcessReturn_Handler(db, tenant, cashier).Handle(cmd2, CancellationToken.None);
        Assert.False(second.IsSuccess);
        Assert.Equal(ReturnErrorCodes.ApprovalInvalid, second.Code);
    }

    [PostgreSqlC1Fact]
    public async Task P0_5_Cashier_TokenForDifferentPayload_OrExpired_OrOtherCashier_Denied()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var cashier = new TestUserContext { Role = "Cashier" };

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(20m, 100m, 18m) });

        // Approved 9 units, cashier now tries 10.
        var t1 = await IssueReturnToken(db, tid, cashier.UserId, saleId, new[] { (ids[0], 9m) }, 1062.00m);
        var c1 = ReturnCmd(saleId, (ids[0], 10m)); c1.ReturnApprovalTokenId = t1.Id;
        var r1 = await new ProcessReturn_Handler(db, tenant, cashier).Handle(c1, CancellationToken.None);
        Assert.False(r1.IsSuccess); Assert.Equal(ReturnErrorCodes.ApprovalInvalid, r1.Code);

        // Expired.
        var t2 = await IssueReturnToken(db, tid, cashier.UserId, saleId, new[] { (ids[0], 9m) }, 1062.00m,
            DateTime.UtcNow.AddSeconds(-1));
        var c2 = ReturnCmd(saleId, (ids[0], 9m)); c2.ReturnApprovalTokenId = t2.Id;
        var r2 = await new ProcessReturn_Handler(db, tenant, cashier).Handle(c2, CancellationToken.None);
        Assert.False(r2.IsSuccess); Assert.Contains("expired", r2.Error);

        // Issued to another cashier.
        var t3 = await IssueReturnToken(db, tid, Guid.NewGuid(), saleId, new[] { (ids[0], 9m) }, 1062.00m);
        var c3 = ReturnCmd(saleId, (ids[0], 9m)); c3.ReturnApprovalTokenId = t3.Id;
        var r3 = await new ProcessReturn_Handler(db, tenant, cashier).Handle(c3, CancellationToken.None);
        Assert.False(r3.IsSuccess); Assert.Contains("different cashier", r3.Error);

        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.SaleReturns.CountAsync());
    }

    [PostgreSqlC1Fact]
    public async Task P0_5_RequestToken_TwiceForSameSale_AfterExpiry_BothIssued_SecondOneUsable()
    {
        // Regression: approval_tokens allows one UNCONSUMED token per reference entity.
        // An expired, never-consumed approval must not block a fresh one for the same sale.
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var cashier = new TestUserContext { Role = "Cashier" };

        var hasher = new PasswordHasher();
        var manager = new User
        {
            TenantId = tid, Email = $"mgr-{Guid.NewGuid():N}@example.com", PasswordHash = "x",
            PinHash = hasher.Hash("1234"), FullName = "P0 Manager", Role = UserRole.StoreManager,
            IsActive = true, CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(manager);
        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(20m, 100m, 18m) });

        var request = new RequestReturnLimitToken_Command
        {
            ManagerEmail = manager.Email, Pin = "1234", OriginalSaleId = saleId,
            Items = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 9m } }
        };
        var issuer = new RequestReturnLimitToken_Handler(db, tenant, cashier, hasher);

        var first = await issuer.Handle(request, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal(1062.00m, first.Data!.ApprovedRefundTotal);

        // Let the first approval lapse unused.
        await db.ApprovalTokens.Where(t => t.Id == first.Data.ApprovalTokenId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddSeconds(-1)));
        db.ChangeTracker.Clear();

        var second = await issuer.Handle(request, CancellationToken.None);
        Assert.True(second.IsSuccess, second.Error);

        var cmd = ReturnCmd(saleId, (ids[0], 9m));
        cmd.ReturnApprovalTokenId = second.Data!.ApprovalTokenId;
        var ret = await new ProcessReturn_Handler(db, tenant, cashier).Handle(cmd, CancellationToken.None);
        Assert.True(ret.IsSuccess, ret.Error);

        db.ChangeTracker.Clear();
        var consumed = await db.ApprovalTokens.SingleAsync(t => t.Id == second.Data.ApprovalTokenId);
        Assert.Equal("SaleReturn", consumed.ReferenceEntityType);
        Assert.Equal(ret.Data!.SaleReturnId, consumed.ReferenceEntityId);
    }

    [PostgreSqlC1Fact]
    public async Task P0_5_Manager_AboveLimit_NoTokenNeeded()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(20m, 100m, 18m) });
        var res = await new ProcessReturn_Handler(db, tenant, new TestUserContext { Role = "StoreManager" })
            .Handle(ReturnCmd(saleId, (ids[0], 20m)), CancellationToken.None);
        Assert.True(res.IsSuccess, res.Error);
        Assert.Equal(2360.00m, res.Data!.TotalRefundableAmount);
    }

    // C4 final run (D.4, ADR-003 "sale return with damaged disposition"): a return
    // marked Damaged goes into damaged stock at the sale-time cost, never into
    // sellable stock; the refund is unchanged.
    [PostgreSqlC1Fact]
    public async Task D4_DamagedReturn_GoesToDamagedStock_NotSellable_RefundUnchanged()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(3m, 100m, 18m) });
        var variantId = (await db.SaleItems.SingleAsync(i => i.Id == ids[0])).ProductVariantId;
        var cmd = ReturnCmd(saleId, (ids[0], 1m));
        cmd.Items[0].Disposition = SaleReturnDisposition.Damaged;

        var res = await new ProcessReturn_Handler(db, tenant, new TestUserContext())
            .Handle(cmd, CancellationToken.None);
        Assert.True(res.IsSuccess, res.Error);
        Assert.Equal(118.00m, res.Data!.TotalRefundableAmount);

        db.ChangeTracker.Clear();
        var stock = await db.InventoryStocks.IgnoreQueryFilters()
            .SingleAsync(s => s.TenantId == tid && s.ProductVariantId == variantId);
        Assert.Equal(10m, stock.QuantityOnHand);       // sellable untouched
        Assert.Equal(600m, stock.TotalCostValue);
        Assert.Equal(1m, stock.DamagedQuantity);
        Assert.Equal(60m, stock.DamagedCostValue);      // sale-time cost snapshot
        var item = await db.SaleReturnItems.SingleAsync(i => i.SaleReturnId == res.Data.SaleReturnId);
        Assert.Equal(SaleReturnDisposition.Damaged, item.Disposition);
        var ledger = await db.InventoryLedger.IgnoreQueryFilters()
            .SingleAsync(l => l.TenantId == tid && l.ReferenceId == res.Data.SaleReturnId);
        Assert.Equal(MovementType.DamagedStock, ledger.MovementType);
        Assert.Equal(0m, ledger.QuantityChange);
    }

    [PostgreSqlC1Fact]
    public async Task D4_SameLineWithTwoDispositions_Rejected_NothingPersisted()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();

        var (saleId, ids, _) = await SeedPostedSale(db, tid, new[] { new SeedLine(3m, 100m, 18m) });
        var cmd = ReturnCmd(saleId, (ids[0], 1m), (ids[0], 1m));
        cmd.Items[1].Disposition = SaleReturnDisposition.Damaged;

        var res = await new ProcessReturn_Handler(db, tenant, new TestUserContext())
            .Handle(cmd, CancellationToken.None);
        Assert.False(res.IsSuccess);
        db.ChangeTracker.Clear();
        Assert.False(await db.SaleReturns.AnyAsync(r => r.OriginalSaleId == saleId));
    }
}
