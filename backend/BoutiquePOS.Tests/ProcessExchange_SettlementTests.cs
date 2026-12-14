// C4 ADR 007 Section 7.6 - ProcessExchange_Handler rewrite tests.
// Covers the settlement branches that didn't exist before this rewrite:
//   Even      - R == G: pure exchange credit, no cash moves (5.5)
//   G > R     - extra cash tender for the difference, GST on the replacement (5.3)
//   R > G     - the straddling-reservation split, leftover refunded as Cash (5.2)
//   R > G     - same split, leftover refunded as StoreCredit (5.2 / ADR 004)
//   Atomicity - insufficient replacement stock rolls back the return leg too
//
// Uses the same real-Postgres / outer-transaction-rollback pattern as the rest of
// this suite ([PostgreSqlC1Fact], boutiquepos_c1, no residue left behind).

using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Returns.GetReturnById;
using BoutiquePOS.Application.Features.Returns.ProcessExchange;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Application.Features.Reports.Tax;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using BoutiquePOS.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class ProcessExchange_SettlementTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private sealed class NoopAuditLog : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description,
                             Guid? entityId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public void LogInTransaction(AuditAction action, string entityType,
                                     string description, Guid? entityId = null) { }
    }

    private sealed class FakeInvoiceNumberGenerator : IInvoiceNumberGenerator
    {
        private int _counter;
        public Task<string> GenerateNextInvoiceNumberAsync(CancellationToken cancellationToken = default)
            => Task.FromResult($"TEST-EXCH-{Interlocked.Increment(ref _counter):D4}");
    }

    private record SeedLine(decimal Quantity, decimal UnitPrice, decimal GstRate, bool TaxInclusive = false);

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
        t.SetTenant(tid, "c4-exch-" + tid.ToString("N")[..8]);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, TenantContext tenant)
        => new(new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options, tenant);

    /// <summary>Seeds a posted sale (optionally for an identified customer) whose
    /// line values come from the authoritative SaleCalculator - same approach as
    /// C4_P0_ReturnRefund_Tests.SeedPostedSale.</summary>
    private static async Task<(Guid SaleId, List<Guid> SaleItemIds)> SeedPostedSale(
        BoutiqueDbContext db, Guid tid, IReadOnlyList<SeedLine> lines, Guid? customerId = null)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var category = new Domain.Entities.Catalog.Category { TenantId = tid, Name = "ExchCat-" + suffix };
        db.Categories.Add(category);

        var variants = new List<Domain.Entities.Catalog.ProductVariant>();
        for (var i = 0; i < lines.Count; i++)
        {
            var product = new Domain.Entities.Catalog.Product
            {
                TenantId = tid, Name = $"ExchProd-{suffix}-{i}", ProductCode = $"EX-{suffix}-{i}",
                CategoryId = category.Id, GstRate = lines[i].GstRate, IsTaxInclusive = lines[i].TaxInclusive,
                IsActive = true
            };
            var variant = new Domain.Entities.Catalog.ProductVariant
            {
                TenantId = tid, ProductId = product.Id, Sku = $"EX-SKU-{suffix}-{i}",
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
                variants[i].Id, l.Quantity, l.UnitPrice, l.GstRate, l.TaxInclusive, null, null)).ToList(),
            null, null);

        var sale = new Sale
        {
            TenantId = tid, CashierUserId = Guid.NewGuid(), CustomerId = customerId,
            SubTotal = calc.SubTotal, ItemDiscountTotal = calc.ItemDiscountTotal,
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
                GstRate = lines[i].GstRate, TaxInclusiveSnapshot = lines[i].TaxInclusive,
                TaxableAmount = r.TaxableAmount, GstAmount = r.GstAmount, LineTotal = r.LineTotal,
                UnitCostSnapshot = 60m, SkuSnapshot = variants[i].Sku
            };
            db.SaleItems.Add(item);
            ids.Add(item.Id);
        }

        await db.SaveChangesAsync();
        return (sale.Id, ids);
    }

    /// <summary>Seeds a standalone replacement variant with stock (no sale attached).</summary>
    private static async Task<Guid> SeedReplacementVariant(
        BoutiqueDbContext db, Guid tid, decimal sellingPrice, decimal gstRate, decimal stockOnHand = 10m)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var category = new Domain.Entities.Catalog.Category { TenantId = tid, Name = "ExchRepCat-" + suffix };
        var product = new Domain.Entities.Catalog.Product
        {
            TenantId = tid, Name = $"ExchRepProd-{suffix}", ProductCode = $"EXR-{suffix}",
            CategoryId = category.Id, GstRate = gstRate, IsTaxInclusive = false, IsActive = true
        };
        var variant = new Domain.Entities.Catalog.ProductVariant
        {
            TenantId = tid, ProductId = product.Id, Sku = $"EXR-SKU-{suffix}",
            SellingPrice = sellingPrice, IsActive = true
        };
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        db.InventoryStocks.Add(new InventoryStock
        {
            TenantId = tid, ProductVariantId = variant.Id, QuantityOnHand = stockOnHand,
            AverageCost = 40m, TotalCostValue = stockOnHand * 40m, LastUpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return variant.Id;
    }

    private static ProcessExchange_Handler BuildHandler(BoutiqueDbContext db, TenantContext tenant, ICurrentUserContext user)
        => new(db, tenant, user, new FakeInvoiceNumberGenerator(), new NoopAuditLog(), new StoreCreditService(db));

    // ------------------------------------------------------------------
    // Section 5.5 - even exchange, no cash moves.
    // ------------------------------------------------------------------
    [PostgreSqlC1Fact]
    public async Task EvenExchange_NoGst_AppliesFullCredit_NoCashMoves()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // Return: 1 x 100, no GST -> R = 100.00
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(2m, 100m, 0m) });
        // Replacement: 1 x 100, no GST -> G = 100.00 = R
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 100m, gstRate: 0m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Even exchange test"
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(100.00m, result.Data!.ReturnValue);
        Assert.Equal(100.00m, result.Data!.ReplacementSaleGrandTotal);
        Assert.Equal(100.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(0m, result.Data!.AmountCustomerPaid);
        Assert.Equal(0m, result.Data!.AmountRefundedToCustomer);

        db.ChangeTracker.Clear();

        var saleReturn = await db.SaleReturns.IgnoreQueryFilters().SingleAsync(r => r.TenantId == tid);
        Assert.Equal(ReturnStatus.Completed, saleReturn.Status);

        var reservation = await db.RefundReservations.IgnoreQueryFilters().SingleAsync(rr => rr.TenantId == tid);
        Assert.Equal(RefundReservationState.Settled, reservation.State);
        Assert.NotNull(reservation.ResolvedAt);

        var refundTx = await db.RefundTransactions.IgnoreQueryFilters().SingleAsync(t => t.TenantId == tid);
        Assert.Equal(PaymentMode.ExchangeCredit, refundTx.RefundMode);
        Assert.Equal(100.00m, refundTx.RefundAmount);
        Assert.Equal(RefundConfirmationStatus.Confirmed, refundTx.ConfirmationStatus);

        var exchangeTx = await db.ExchangeTransactions.IgnoreQueryFilters().SingleAsync(e => e.TenantId == tid);
        Assert.Equal(100.00m, exchangeTx.ExchangeCreditApplied);
        Assert.NotNull(exchangeTx.ReplacementSaleId);

        var replacementSale = await db.Sales.IgnoreQueryFilters().SingleAsync(s => s.Id == exchangeTx.ReplacementSaleId);
        Assert.Equal(100.00m, replacementSale.GrandTotal);
        var splits = await db.PaymentSplits.IgnoreQueryFilters()
            .Where(p => p.Payment.SaleId == replacementSale.Id).ToListAsync();
        Assert.Single(splits);
        Assert.Equal(PaymentMode.ExchangeCredit, splits[0].PaymentMode);
        Assert.Equal(saleReturn.Id, splits[0].ExchangeSaleReturnId);

        await tx.RollbackAsync();
    }

    // ------------------------------------------------------------------
    // Section 5.3 - G > R: extra cash tender, GST on the replacement.
    // ------------------------------------------------------------------
    [PostgreSqlC1Fact]
    public async Task ReplacementCostsMore_RequiresCashTopUp_AndCarriesGst()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // Return: 1 x 100, no GST -> R = 100.00
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(1m, 100m, 0m) });
        // Replacement: 1 x 150 @ 18% GST -> G = 177.00
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 150m, gstRate: 18m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "G>R exchange test",
            Payments = new List<Application.Features.Billing.CompleteSale.CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 77.00m, CashReceived = 77.00m, CashApplied = 77.00m, ChangeGiven = 0m }
            }
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(100.00m, result.Data!.ReturnValue);
        Assert.Equal(177.00m, result.Data!.ReplacementSaleGrandTotal);
        Assert.Equal(100.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(77.00m, result.Data!.AmountCustomerPaid);
        Assert.True(result.Data!.ReplacementGstAmount > 0m);

        db.ChangeTracker.Clear();

        var exchangeTx = await db.ExchangeTransactions.IgnoreQueryFilters().SingleAsync(e => e.TenantId == tid);
        var replacementSale = await db.Sales.IgnoreQueryFilters().SingleAsync(s => s.Id == exchangeTx.ReplacementSaleId);
        Assert.Equal(177.00m, replacementSale.GrandTotal);
        Assert.True(replacementSale.GstTotal > 0m);

        var splits = await db.PaymentSplits.IgnoreQueryFilters()
            .Where(p => p.Payment.SaleId == replacementSale.Id).ToListAsync();
        Assert.Equal(2, splits.Count);
        Assert.Contains(splits, s => s.PaymentMode == PaymentMode.ExchangeCredit && s.Amount == 100.00m);
        Assert.Contains(splits, s => s.PaymentMode == PaymentMode.Cash && s.Amount == 77.00m);

        // Only one RefundTransaction (the ExchangeCredit one) - no leftover refund in this branch.
        var refundTxs = await db.RefundTransactions.IgnoreQueryFilters().Where(t => t.TenantId == tid).ToListAsync();
        Assert.Single(refundTxs);
        Assert.Equal(PaymentMode.ExchangeCredit, refundTxs[0].RefundMode);

        await tx.RollbackAsync();
    }

    // ------------------------------------------------------------------
    // Section 5.2 - R > G: the straddling-reservation split, Cash leftover.
    // Also covers fractional return quantity (2.5 units).
    // ------------------------------------------------------------------
    [PostgreSqlC1Fact]
    public async Task ReturnWorthMore_SplitsReservation_RefundsCashLeftover_FractionalQty()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // Return: 2.5 x 100, no GST -> R = 250.00 (the one line whose RESERVATION must split).
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(2.5m, 100m, 0m) });
        // Replacement: 1 x 90, no GST -> G = 90.00. creditBudget = 90, leftover = 160.
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 90m, gstRate: 0m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 2.5m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "R>G split test",
            LeftoverRefundMode = PaymentMode.Cash
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(250.00m, result.Data!.ReturnValue);
        Assert.Equal(90.00m, result.Data!.ReplacementSaleGrandTotal);
        Assert.Equal(90.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(160.00m, result.Data!.AmountRefundedToCustomer);
        Assert.Equal(PaymentMode.Cash, result.Data!.LeftoverRefundMode);

        db.ChangeTracker.Clear();

        // C4 A03: physical ReturnQuantity is NEVER split any more - the one
        // original SaleItem produces exactly ONE SaleReturnItem row, carrying
        // the full 2.5 units and the full 250.00 line value.
        var returnItems = await db.SaleReturnItems.IgnoreQueryFilters()
            .Where(ri => ri.OriginalSaleItemId == ids[0]).ToListAsync();
        var returnItem = Assert.Single(returnItems);
        Assert.Equal(2.5m, returnItem.ReturnQuantity);
        Assert.Equal(250.00m, returnItem.LineTotal);

        // The VALUE is still split - across two RefundReservation rows against
        // the SAME SaleReturnItemId (C4 A03 ADR 002 addendum), not across two
        // SaleReturnItem rows. The primary row keeps the line's full
        // ReservedQuantity; the companion's ReservedQuantity is 0 by
        // convention, so summing ReservedQuantity never double-counts stock.
        var reservations = await db.RefundReservations.IgnoreQueryFilters()
            .Where(rr => rr.TenantId == tid).ToListAsync();
        Assert.Equal(2, reservations.Count);
        Assert.All(reservations, rr => Assert.Equal(returnItem.Id, rr.SaleReturnItemId));
        Assert.All(reservations, rr => Assert.Equal(RefundReservationState.Settled, rr.State));
        Assert.Equal(250.00m, reservations.Sum(rr => rr.ReservedAmount));
        Assert.Equal(2.5m, reservations.Sum(rr => rr.ReservedQuantity)); // conserved: 2.5 + 0

        var creditReservation = Assert.Single(reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.ExchangeCredit);
        Assert.Equal(90.00m, creditReservation.ReservedAmount);
        Assert.Equal(2.5m, creditReservation.ReservedQuantity); // primary row: keeps the full quantity

        var leftoverReservation = Assert.Single(reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.Refund);
        Assert.Equal(160.00m, leftoverReservation.ReservedAmount);
        Assert.Equal(0m, leftoverReservation.ReservedQuantity); // companion row: convention

        var refundTxs = await db.RefundTransactions.IgnoreQueryFilters()
            .Where(t => t.TenantId == tid).ToListAsync();
        Assert.Equal(2, refundTxs.Count);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.ExchangeCredit && t.RefundAmount == 90.00m
                                      && t.RefundReservationId == creditReservation.Id);
        var cashLeftover = Assert.Single(refundTxs, t => t.RefundMode == PaymentMode.Cash);
        Assert.Equal(160.00m, cashLeftover.RefundAmount);
        Assert.Equal(RefundConfirmationStatus.Confirmed, cashLeftover.ConfirmationStatus);
        Assert.NotNull(cashLeftover.ShiftId);
        Assert.Equal(leftoverReservation.Id, cashLeftover.RefundReservationId);

        var saleReturn = await db.SaleReturns.IgnoreQueryFilters().SingleAsync(r => r.TenantId == tid);
        Assert.Equal(ReturnStatus.Completed, saleReturn.Status);
        Assert.Equal(250.00m, saleReturn.TotalRefundableAmount);

        // C4 A03: the refund-history view (GetReturnById) must separate the
        // ExchangeCredit portion from the money actually refunded to the customer.
        var tracker = new RefundReservationAttemptTracker(cs);
        var detail = await new GetReturnById_Handler(db, tenant, tracker)
            .Handle(new GetReturnById_Query { ReturnId = saleReturn.Id }, CancellationToken.None);
        Assert.True(detail.IsSuccess, detail.Error);
        Assert.Equal(160.00m, detail.Data!.RefundedAmount);
        Assert.Equal(90.00m, detail.Data!.ExchangeCreditAppliedAmount);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task ReturnWorthMore_LeftoverAsStoreCredit_CreditsCustomerLedger()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        var customer = new Domain.Entities.Customer.Customer
        {
            TenantId = tid, Name = "Exchange Test Customer", MobileNumber = "9999900000", IsActive = true
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        // Return: 2 x 100, no GST -> R = 200.00
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(2m, 100m, 0m) }, customerId: customer.Id);
        // Replacement: 1 x 50 -> G = 50.00. creditBudget = min(200, 50) = 50.
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 50m, gstRate: 0m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 2m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "R>G store-credit leftover test",
            // C4 A03: ReturnQuantity (2, a whole number) plays no part in the
            // allocation any more - creditBudget = min(200, 50) = 50 exactly,
            // so customerOwes = 50-50 = 0 (no additional payment allowed) and
            // leftoverOwed = 200-50 = 150. Before this fix, the old whole-unit
            // rule would have rounded creditBudget DOWN to 0 (even one whole
            // unit, 100.00, didn't fit the 50.00 budget) and required the
            // customer to pay the full 50.00 separately - exactly the defect
            // this fix removes.
            LeftoverRefundMode = PaymentMode.StoreCredit
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(50.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(0m, result.Data!.AmountCustomerPaid);
        Assert.Equal(150.00m, result.Data!.AmountRefundedToCustomer);

        db.ChangeTracker.Clear();

        // ReturnQuantity is never split - one SaleReturnItem row, full 2 units.
        var returnItem = await db.SaleReturnItems.IgnoreQueryFilters()
            .SingleAsync(ri => ri.OriginalSaleItemId == ids[0]);
        Assert.Equal(2m, returnItem.ReturnQuantity);
        Assert.Equal(200.00m, returnItem.LineTotal);

        var reservations = await db.RefundReservations.IgnoreQueryFilters()
            .Where(rr => rr.TenantId == tid).ToListAsync();
        Assert.Equal(2, reservations.Count);
        var creditReservation = Assert.Single(reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.ExchangeCredit);
        Assert.Equal(50.00m, creditReservation.ReservedAmount);
        var leftoverReservation = Assert.Single(reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.Refund);
        Assert.Equal(150.00m, leftoverReservation.ReservedAmount);

        var storeCredit = new StoreCreditService(db);
        var balance = await storeCredit.GetBalanceAsync(tid, customer.Id, CancellationToken.None);
        Assert.Equal(150.00m, balance);

        var refundTxs = await db.RefundTransactions.IgnoreQueryFilters().Where(t => t.TenantId == tid).ToListAsync();
        Assert.Equal(2, refundTxs.Count);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.ExchangeCredit && t.RefundAmount == 50.00m);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.StoreCredit && t.RefundAmount == 150.00m);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task InsufficientReplacementStock_RollsBackEntireExchange_NoReturnPersisted()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(1m, 100m, 0m) });
        // Only 1 unit of replacement stock, but the command asks for 5.
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 100m, gstRate: 0m, stockOnHand: 1m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 5m,
            ReturnReason = "Atomicity test - insufficient stock"
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.False(result.IsSuccess);

        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.SaleReturns.IgnoreQueryFilters().CountAsync(r => r.TenantId == tid));
        Assert.Equal(0, await db.RefundReservations.IgnoreQueryFilters().CountAsync(rr => rr.TenantId == tid));
        Assert.Equal(0, await db.ExchangeTransactions.IgnoreQueryFilters().CountAsync(e => e.TenantId == tid));

        await tx.RollbackAsync();
    }

    // ------------------------------------------------------------------
    // Atomicity (concurrency) - A03 coverage gap: a failure that happens AFTER
    // the return leg has been fully processed (steps 1-12 of Handle: locked,
    // quoted, credit-split, settled in memory) but BEFORE the replacement
    // sale's stock decrement succeeds. InsufficientReplacementStock_* above
    // only exercises the handler's early, pure in-memory step-3 check, which
    // fires before the return leg is touched at all - a different and
    // strictly earlier failure point. Within a single sequential call, the
    // early check and SalePostingService's conditional UPDATE always see the
    // same unmutated stock row, so the only way to make the UPDATE fail AFTER
    // the early check has passed is genuine concurrent depletion from a
    // second connection - the same approach Dcore2ConcurrencyTests.cs already
    // uses for CompleteSale_Handler's identical conditional-UPDATE path. Two
    // independent exchanges (separate original sales, separate cashiers/
    // shifts, separate DbContexts/connections) race for the same single unit
    // of replacement stock; Postgres's own row-level locking on the
    // conditional UPDATE - not test-side timing - guarantees exactly one
    // wins. This test therefore does not use the outer
    // BeginTransactionAsync/RollbackAsync wrapper the rest of this file uses
    // (each race participant needs its own real, independently-committing
    // connection), and relies on a fresh random TenantId for isolation
    // instead, matching Dcore2ConcurrencyTests' own convention.
    // ------------------------------------------------------------------
    [PostgreSqlC1Fact]
    public async Task Concurrent_TwoExchanges_OneUnitReplacementStock_LoserRollsBackReturnLegEntirely()
    {
        var cs = GetCs();
        var tid = Guid.NewGuid();
        var tenant = NewTenant(tid);

        Guid saleId1, saleId2, itemId1, itemId2, replacementVariantId;
        await using (var seedDb = NewDb(cs, tenant))
        {
            var (s1, ids1) = await SeedPostedSale(seedDb, tid, new[] { new SeedLine(1m, 100m, 0m) });
            var (s2, ids2) = await SeedPostedSale(seedDb, tid, new[] { new SeedLine(1m, 100m, 0m) });
            saleId1 = s1; itemId1 = ids1[0];
            saleId2 = s2; itemId2 = ids2[0];
            // Exactly one unit on hand: only one of the two concurrent
            // exchanges below can ever obtain the replacement.
            replacementVariantId = await SeedReplacementVariant(
                seedDb, tid, sellingPrice: 100m, gstRate: 0m, stockOnHand: 1m);
        }

        var cmd1 = new ProcessExchange_Command
        {
            OriginalSaleId = saleId1,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = itemId1, ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Concurrency race test - requester A"
        };
        var cmd2 = new ProcessExchange_Command
        {
            OriginalSaleId = saleId2,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = itemId2, ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Concurrency race test - requester B"
        };

        var task1 = RunExchangeOnOwnConnection(cs, tenant, cmd1);
        var task2 = RunExchangeOnOwnConnection(cs, tenant, cmd2);
        var results = await Task.WhenAll(task1, task2);

        // Exactly one of the two genuinely independent, concurrently-racing
        // requests can win the single unit; this is not an ">= 1" idempotency
        // check (Dcore2ConcurrencyTests' CompleteSale case) - it is a true
        // scarce-resource race, so it must be exactly one success, one failure.
        Assert.Equal(1, results.Count(r => r.IsSuccess));
        var loserIndex = results[0].IsSuccess ? 1 : 0;
        Assert.Contains("Insufficient stock", results[loserIndex].Error);

        var loserSaleId = loserIndex == 0 ? saleId1 : saleId2;

        await using var verifyDb = NewDb(cs, tenant);

        // The loser's return leg - fully built in memory through step 12 -
        // must have left no trace at all once its sale leg's stock-decrement
        // failed and the whole ambient transaction rolled back.
        Assert.Equal(0, await verifyDb.SaleReturns.IgnoreQueryFilters()
            .CountAsync(r => r.TenantId == tid && r.OriginalSaleId == loserSaleId));

        // Tenant-wide: exactly one return, one settled reservation, one
        // exchange, one replacement sale (2 seeded originals + 1 winner), and
        // the replacement variant's stock is fully and only once consumed.
        Assert.Equal(1, await verifyDb.SaleReturns.IgnoreQueryFilters().CountAsync(r => r.TenantId == tid));
        Assert.Equal(1, await verifyDb.RefundReservations.IgnoreQueryFilters().CountAsync(rr => rr.TenantId == tid));
        Assert.Equal(1, await verifyDb.ExchangeTransactions.IgnoreQueryFilters().CountAsync(e => e.TenantId == tid));
        Assert.Equal(3, await verifyDb.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == tid));

        var stock = await verifyDb.InventoryStocks.IgnoreQueryFilters()
            .SingleAsync(s => s.TenantId == tid && s.ProductVariantId == replacementVariantId);
        Assert.Equal(0m, stock.QuantityOnHand);
    }

    private static async Task<Result<ProcessExchange_Response>> RunExchangeOnOwnConnection(
        string cs, TenantContext tenant, ProcessExchange_Command cmd)
    {
        // Own DbContext/connection per concurrent participant, exactly like
        // Dcore2ConcurrencyTests.RunHandler - the race depends on these being
        // two real, independent connections, not one context reused twice.
        await using var db = NewDb(cs, tenant);
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tenant.TenantId, user.UserId);
        return await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
    }

    // ------------------------------------------------------------------
    // C4 P0-5 - cashier-above-limit approval token, applied to the exchange's
    // return leg. Mirrors C4_P0_ReturnRefund_Tests.IssueReturnToken /
    // P0_5_Cashier_* exactly, just driven through ProcessExchange_Handler.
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
            ReferenceEntityType = null, ReferenceEntityId = null,
            IssuedAt = now, ExpiresAt = expiresAt ?? now.AddSeconds(60),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeReturnLimitHash(
                saleId, lines.Select(l => (l.SaleItemId, l.Qty)), total)
        };
        db.ApprovalTokens.Add(token);
        await db.SaveChangesAsync();
        return token;
    }

    [PostgreSqlC1Fact]
    public async Task Cashier_ReturnLegAboveLimit_NoToken_Denied_NothingPersisted()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var cashier = new TestUserContext { Role = "Cashier" };
        await TestShifts.EnsureOpenAsync(db, tid, cashier.UserId);

        // 9 units x 100 @ 18% GST -> R = 900 + 162 = 1062.00 > the 1000.00 default limit.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(20m, 100m, 18m) });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 1062m, gstRate: 0m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 9m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Above-limit test, no token"
        };

        var result = await BuildHandler(db, tenant, cashier).Handle(cmd, CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Equal(ReturnErrorCodes.ApprovalRequired, result.Code);

        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.SaleReturns.IgnoreQueryFilters().CountAsync(r => r.TenantId == tid));
        Assert.Equal(0, await db.ExchangeTransactions.IgnoreQueryFilters().CountAsync(e => e.TenantId == tid));

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Cashier_ReturnLegAboveLimit_ValidToken_Succeeds_TokenConsumedAndLinked_ReuseDenied()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var cashier = new TestUserContext { Role = "Cashier" };
        await TestShifts.EnsureOpenAsync(db, tid, cashier.UserId);

        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(20m, 100m, 18m) });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 1062m, gstRate: 0m);
        var lines = new[] { (ids[0], 9m) };
        var token = await IssueReturnToken(db, tid, cashier.UserId, saleId, lines, 1062.00m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 9m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Above-limit test, with token",
            ReturnApprovalTokenId = token.Id,
        };

        var first = await BuildHandler(db, tenant, cashier).Handle(cmd, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal(1062.00m, first.Data!.ReturnValue);

        db.ChangeTracker.Clear();

        var stored = await db.ApprovalTokens.IgnoreQueryFilters().SingleAsync(t => t.Id == token.Id);
        Assert.NotNull(stored.ConsumedAt);

        var header = await db.SaleReturns.IgnoreQueryFilters().SingleAsync(r => r.Id == first.Data.SaleReturnId);
        Assert.Equal(token.Id, header.ReturnApprovalTokenId);

        // Reusing the same (now-consumed) token for an identical second exchange must be denied.
        var cmd2 = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 9m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Reuse attempt",
            ReturnApprovalTokenId = token.Id,
        };
        var second = await BuildHandler(db, tenant, cashier).Handle(cmd2, CancellationToken.None);
        Assert.False(second.IsSuccess);
        Assert.Equal(ReturnErrorCodes.ApprovalInvalid, second.Code);

        await tx.RollbackAsync();
    }

    // ------------------------------------------------------------------
    // ADR 007 / Tax reporting - the replacement sale is a real posted Sale, so it
    // must show up (with its correct GST) in the same HSN/GST report any other
    // sale would, with no special-casing or silent exclusion.
    // ------------------------------------------------------------------
    [PostgreSqlC1Fact]
    public async Task ReplacementSale_GstAppearsInTaxHsnReport()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // Return: 1 x 100, no GST -> R = 100.00.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(1m, 100m, 0m) });
        // Replacement: 2 x 200 @ 18% GST -> taxable 400.00, GST 72.00, G = 472.00.
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 200m, gstRate: 18m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 2m,
            ReturnReason = "GST-on-replacement report test",
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 372.00m, CashReceived = 372.00m }
            }
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(472.00m, result.Data!.ReplacementSaleGrandTotal);
        Assert.Equal(72.00m, result.Data!.ReplacementGstAmount);

        db.ChangeTracker.Clear();

        var reportHandler = new GetTaxHsnReport_Handler(db, tenant);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var reportResult = await reportHandler.Handle(
            new GetTaxHsnReport_Query(today.AddDays(-2), today.AddDays(2)), CancellationToken.None);
        Assert.True(reportResult.IsSuccess, reportResult.Error);

        // Both the return's original sale (0% GST) and the replacement sale (18% GST)
        // are real Sale rows for this tenant; only the replacement contributes to the
        // 18% bucket, and it must carry the full 72.00 GST, not some partial/zeroed value.
        var row18 = reportResult.Data!.Rows.SingleOrDefault(r => r.GstRate == 18m);
        Assert.NotNull(row18);
        Assert.Equal(400.00m, row18!.TaxableAmount);
        Assert.Equal(72.00m, row18.GstAmount);
        Assert.Equal(472.00m, row18.LineAmount);

        await tx.RollbackAsync();
    }

    // ------------------------------------------------------------------
    // C4 A03 (owner-approved 2026-12-04) - value-only reservation allocation.
    // ExchangeCreditApplied = min(R, G) exactly, consumed strictly in request
    // order: a line that fits fully within the remaining budget is wholly
    // ExchangeCredit; a line that doesn't fit at all is wholly Refund
    // (leftover); a line that straddles has its RESERVATION split in two
    // (ExchangeCredit + Refund), never its ReturnQuantity or SaleReturnItem.
    // There is no more whole-unit/fractional distinction and no skip-ahead to
    // a later cheaper line - every rupee of the budget is always used.
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task MultiLine_CreditAllocatedInRequestOrder_NotSeedOrder()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // Two lines seeded as [A(800), B(500)], but submitted in REQUEST order
        // [B, A]. ReturnQuoteBuilder.BuildAsync groups by first-appearance of
        // the REQUEST (not by SaleItem/seed order), and the settlement loop
        // must walk saleReturnItems in that same order. If credit ever
        // followed seed order instead, A (not B) would be the one fully
        // credited first, and the straddling line would be different.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[]
        {
            new SeedLine(1m, 800m, 0m), // ids[0] = "A"
            new SeedLine(1m, 500m, 0m)  // ids[1] = "B"
        });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 800m, gstRate: 0m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput>
            {
                new() { SaleItemId = ids[1], ReturnQuantity = 1m }, // B submitted first
                new() { SaleItemId = ids[0], ReturnQuantity = 1m }  // A submitted second
            },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Line ordering test",
            LeftoverRefundMode = PaymentMode.Cash
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(1300.00m, result.Data!.ReturnValue); // 800 + 500
        Assert.Equal(800.00m, result.Data!.ReplacementSaleGrandTotal);
        // creditBudget = min(1300, 800) = 800. B (500) is processed FIRST per
        // request order and fits the 800 budget fully, leaving 300; A (800)
        // then straddles the remaining 300 - it is never skipped, only split.
        Assert.Equal(800.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(0m, result.Data!.AmountCustomerPaid);         // 800 - 800
        Assert.Equal(500.00m, result.Data!.AmountRefundedToCustomer); // 1300 - 800

        db.ChangeTracker.Clear();

        var aItem = await db.SaleReturnItems.IgnoreQueryFilters().SingleAsync(ri => ri.OriginalSaleItemId == ids[0]);
        var bItem = await db.SaleReturnItems.IgnoreQueryFilters().SingleAsync(ri => ri.OriginalSaleItemId == ids[1]);
        Assert.Equal(1m, aItem.ReturnQuantity);
        Assert.Equal(1m, bItem.ReturnQuantity);

        var reservations = await db.RefundReservations.IgnoreQueryFilters().Where(rr => rr.TenantId == tid).ToListAsync();
        Assert.Equal(3, reservations.Count); // B unsplit (1) + A split (2)

        var bReservation = Assert.Single(reservations, rr => rr.SaleReturnItemId == bItem.Id);
        Assert.Equal(500.00m, bReservation.ReservedAmount);
        Assert.Equal(RefundReservationAllocationKind.ExchangeCredit, bReservation.AllocationKind);

        var aReservations = reservations.Where(rr => rr.SaleReturnItemId == aItem.Id).ToList();
        Assert.Equal(2, aReservations.Count);
        Assert.Equal(800.00m, aReservations.Sum(rr => rr.ReservedAmount));
        var aCredit = Assert.Single(aReservations, rr => rr.AllocationKind == RefundReservationAllocationKind.ExchangeCredit);
        Assert.Equal(300.00m, aCredit.ReservedAmount);
        var aLeftover = Assert.Single(aReservations, rr => rr.AllocationKind == RefundReservationAllocationKind.Refund);
        Assert.Equal(500.00m, aLeftover.ReservedAmount);

        var refundTxs = await db.RefundTransactions.IgnoreQueryFilters().Where(t => t.TenantId == tid).ToListAsync();
        Assert.Equal(3, refundTxs.Count);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.ExchangeCredit && t.RefundAmount == 500.00m);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.ExchangeCredit && t.RefundAmount == 300.00m);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.Cash && t.RefundAmount == 500.00m);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task FirstLineStraddles_ExhaustsBudget_SecondLineEntirelyLeftover()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // C4 A03: the settlement loop never skips ahead to find a cheaper
        // later line (the old whole-unit rule did). It consumes the budget
        // strictly in request order: line 1 (1200) straddles the 1000 budget
        // (splitting its reservation 1000/200), which exhausts the budget
        // completely - line 2 (600), though individually affordable, gets
        // ZERO credit and goes entirely to leftover.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[]
        {
            new SeedLine(1m, 1200m, 0m), // line 1 - straddles, consumes the whole budget
            new SeedLine(1m, 600m, 0m)   // line 2 - entirely leftover, even though it would fit alone
        });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 1000m, gstRate: 0m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput>
            {
                new() { SaleItemId = ids[0], ReturnQuantity = 1m },
                new() { SaleItemId = ids[1], ReturnQuantity = 1m }
            },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "First-line-straddles test",
            LeftoverRefundMode = PaymentMode.Cash
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(1800.00m, result.Data!.ReturnValue); // 1200 + 600
        Assert.Equal(1000.00m, result.Data!.ReplacementSaleGrandTotal);
        Assert.Equal(1000.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(0m, result.Data!.AmountCustomerPaid);         // 1000 - 1000
        Assert.Equal(800.00m, result.Data!.AmountRefundedToCustomer); // 1800 - 1000

        db.ChangeTracker.Clear();

        // Neither SaleReturnItem is split - ReturnQuantity and LineTotal are untouched.
        var line1Item = await db.SaleReturnItems.IgnoreQueryFilters().SingleAsync(ri => ri.OriginalSaleItemId == ids[0]);
        Assert.Equal(1m, line1Item.ReturnQuantity);
        Assert.Equal(1200.00m, line1Item.LineTotal);

        var line2Item = await db.SaleReturnItems.IgnoreQueryFilters().SingleAsync(ri => ri.OriginalSaleItemId == ids[1]);
        Assert.Equal(1m, line2Item.ReturnQuantity);
        Assert.Equal(600.00m, line2Item.LineTotal);

        var reservations = await db.RefundReservations.IgnoreQueryFilters().Where(rr => rr.TenantId == tid).ToListAsync();
        Assert.Equal(3, reservations.Count); // line1 split (2) + line2 unsplit (1)

        var line1Reservations = reservations.Where(rr => rr.SaleReturnItemId == line1Item.Id).ToList();
        Assert.Equal(2, line1Reservations.Count);
        var line1Credit = Assert.Single(line1Reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.ExchangeCredit);
        Assert.Equal(1000.00m, line1Credit.ReservedAmount);
        var line1Leftover = Assert.Single(line1Reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.Refund);
        Assert.Equal(200.00m, line1Leftover.ReservedAmount);

        var line2Reservation = Assert.Single(reservations, rr => rr.SaleReturnItemId == line2Item.Id);
        Assert.Equal(600.00m, line2Reservation.ReservedAmount);
        Assert.Equal(RefundReservationAllocationKind.Refund, line2Reservation.AllocationKind);

        var refundTxs = await db.RefundTransactions.IgnoreQueryFilters().Where(t => t.TenantId == tid).ToListAsync();
        Assert.Equal(3, refundTxs.Count);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.ExchangeCredit && t.RefundAmount == 1000.00m);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.Cash && t.RefundAmount == 200.00m);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.Cash && t.RefundAmount == 600.00m);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task SingleMultiUnitLine_StraddlesExactly_QuantityNeverSplit_StockFullyReversed()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // 3 units @ 500 each (1500 total), 0% GST. creditBudget = min(1500, 1100)
        // = 1100 exactly - the reservation splits 1100/400, but ReturnQuantity
        // (3) is never divided and the full 3 units are reversed to stock.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(3m, 500m, 0m) });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 1100m, gstRate: 0m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 3m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Single multi-unit line straddle test",
            LeftoverRefundMode = PaymentMode.Cash
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(1500.00m, result.Data!.ReturnValue);
        Assert.Equal(1100.00m, result.Data!.ReplacementSaleGrandTotal);
        Assert.Equal(1100.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(0m, result.Data!.AmountCustomerPaid);
        Assert.Equal(400.00m, result.Data!.AmountRefundedToCustomer);

        db.ChangeTracker.Clear();

        var returnItem = await db.SaleReturnItems.IgnoreQueryFilters().SingleAsync(ri => ri.OriginalSaleItemId == ids[0]);
        Assert.Equal(3m, returnItem.ReturnQuantity); // never split
        Assert.Equal(1500.00m, returnItem.LineTotal);

        var reservations = await db.RefundReservations.IgnoreQueryFilters()
            .Where(rr => rr.TenantId == tid).ToListAsync();
        Assert.Equal(2, reservations.Count);
        Assert.Equal(3m, reservations.Sum(rr => rr.ReservedQuantity)); // 3 + 0, conserved
        var credit = Assert.Single(reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.ExchangeCredit);
        Assert.Equal(1100.00m, credit.ReservedAmount);
        Assert.Equal(3m, credit.ReservedQuantity); // primary row: full quantity
        var leftover = Assert.Single(reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.Refund);
        Assert.Equal(400.00m, leftover.ReservedAmount);
        Assert.Equal(0m, leftover.ReservedQuantity); // companion row: convention

        var stock = await db.InventoryStocks.IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == returnItem.ProductVariantId);
        // Started at 10 (seed default), all 3 returned units reversed back in full.
        Assert.Equal(13m, stock.QuantityOnHand);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task MixedFractionalAndWholeUnitLines_EachFollowsOwnRule()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // C4 A03: there is no more "whole-unit" vs "fractional" distinction -
        // every line's RESERVATION is allocated by value, in request order,
        // against the same exact creditBudget = min(R, G). A whole-quantity
        // line and a fractional-quantity line are handled identically; this
        // test keeps both to confirm ReturnQuantity (whole or fractional) is
        // never touched by the allocation, only ReservedAmount is.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[]
        {
            new SeedLine(1m, 100m, 0m),   // "B" - whole-quantity
            new SeedLine(1.5m, 200m, 0m)  // "A" - fractional quantity (1.5 units @ 200 = 300 total)
        });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 250m, gstRate: 0m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput>
            {
                new() { SaleItemId = ids[0], ReturnQuantity = 1m },   // B first - fits fully within budget
                new() { SaleItemId = ids[1], ReturnQuantity = 1.5m }  // A second - straddles
            },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Mixed fractional/whole-quantity test",
            LeftoverRefundMode = PaymentMode.Cash
            // creditBudget = min(400, 250) = 250; customerOwes = 250-250 = 0, so no additional payment is needed.
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(400.00m, result.Data!.ReturnValue); // 100 + 300
        Assert.Equal(250.00m, result.Data!.ReplacementSaleGrandTotal);
        Assert.Equal(250.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(0m, result.Data!.AmountCustomerPaid);
        Assert.Equal(150.00m, result.Data!.AmountRefundedToCustomer); // 400 - 250

        db.ChangeTracker.Clear();

        // B: unsplit SaleReturnItem, single fully-credited reservation.
        var bItems = await db.SaleReturnItems.IgnoreQueryFilters()
            .Where(ri => ri.OriginalSaleItemId == ids[0]).ToListAsync();
        var bItem = Assert.Single(bItems);
        Assert.Equal(1m, bItem.ReturnQuantity);
        Assert.Equal(100.00m, bItem.LineTotal);

        var bReservations = await db.RefundReservations.IgnoreQueryFilters()
            .Where(rr => rr.TenantId == tid && rr.SaleReturnItemId == bItem.Id).ToListAsync();
        var bReservation = Assert.Single(bReservations);
        Assert.Equal(100.00m, bReservation.ReservedAmount);
        Assert.Equal(1m, bReservation.ReservedQuantity);
        Assert.Equal(RefundReservationAllocationKind.ExchangeCredit, bReservation.AllocationKind);

        // A: unsplit SaleReturnItem (ReturnQuantity stays 1.5 - never divided),
        // but its RESERVATION splits into two rows against the same
        // SaleReturnItemId, exactly like the straddling-reservation test above.
        var aItems = await db.SaleReturnItems.IgnoreQueryFilters()
            .Where(ri => ri.OriginalSaleItemId == ids[1]).ToListAsync();
        var aItem = Assert.Single(aItems);
        Assert.Equal(1.5m, aItem.ReturnQuantity);
        Assert.Equal(300.00m, aItem.LineTotal);

        var aReservations = await db.RefundReservations.IgnoreQueryFilters()
            .Where(rr => rr.TenantId == tid && rr.SaleReturnItemId == aItem.Id).ToListAsync();
        Assert.Equal(2, aReservations.Count);
        Assert.Equal(300.00m, aReservations.Sum(rr => rr.ReservedAmount));
        Assert.Equal(1.5m, aReservations.Sum(rr => rr.ReservedQuantity)); // conserved: 1.5 + 0

        var aCredit = Assert.Single(aReservations, rr => rr.AllocationKind == RefundReservationAllocationKind.ExchangeCredit);
        Assert.Equal(150.00m, aCredit.ReservedAmount);
        Assert.Equal(1.5m, aCredit.ReservedQuantity); // primary row keeps the full quantity

        var aLeftover = Assert.Single(aReservations, rr => rr.AllocationKind == RefundReservationAllocationKind.Refund);
        Assert.Equal(150.00m, aLeftover.ReservedAmount);
        Assert.Equal(0m, aLeftover.ReservedQuantity); // companion row: convention

        var refundTxs = await db.RefundTransactions.IgnoreQueryFilters().Where(t => t.TenantId == tid).ToListAsync();
        Assert.Equal(3, refundTxs.Count);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.ExchangeCredit && t.RefundAmount == 100.00m);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.ExchangeCredit && t.RefundAmount == 150.00m);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.Cash && t.RefundAmount == 150.00m);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task GstBearingLine_StraddlesReservation_SaleReturnItemSnapshotsUntouched()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // 2 units @ 1000 each, 18% GST -> taxable 2000.00, GST 360.00, R = 2360.00.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(2m, 1000m, 18m) });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 1200m, gstRate: 0m);

        db.ChangeTracker.Clear();
        var originalItem = await db.SaleItems.IgnoreQueryFilters().SingleAsync(i => i.Id == ids[0]);
        // Confirm the actual posted totals before relying on them below, rather
        // than assuming them.
        Assert.Equal(2000.00m, originalItem.TaxableAmount);
        Assert.Equal(360.00m, originalItem.GstAmount);
        Assert.Equal(2360.00m, originalItem.LineTotal);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 2m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "GST-bearing straddle reconciliation test",
            // creditBudget = min(2360, 1200) = 1200 exactly; customerOwes =
            // 1200-1200 = 0; leftoverOwed = 2360-1200 = 1160.
            LeftoverRefundMode = PaymentMode.Cash
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(2360.00m, result.Data!.ReturnValue);
        Assert.Equal(1200.00m, result.Data!.ReplacementSaleGrandTotal);
        Assert.Equal(1200.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(0m, result.Data!.AmountCustomerPaid);
        Assert.Equal(1160.00m, result.Data!.AmountRefundedToCustomer);

        db.ChangeTracker.Clear();

        // C4 A03: the SaleReturnItem is a single, UNSPLIT row - its GST
        // snapshot fields are an exact, untouched copy of the original
        // SaleItem's, never divided or recomputed, because only the
        // RESERVATION'S value is split, not the return line itself.
        var returnItem = await db.SaleReturnItems.IgnoreQueryFilters().SingleAsync(ri => ri.OriginalSaleItemId == ids[0]);
        Assert.Equal(2m, returnItem.ReturnQuantity);
        Assert.Equal(originalItem.LineTotal, returnItem.LineTotal);
        Assert.Equal(originalItem.TaxableAmount, returnItem.TaxableAmountSnapshot);
        Assert.Equal(originalItem.GstAmount, returnItem.GstAmountSnapshot);
        Assert.Equal(originalItem.UnitCostSnapshot, returnItem.UnitCostSnapshot);

        // The reservation split still reconciles exactly to the line's total
        // GST-inclusive value, even though GST itself isn't tracked per-reservation.
        var reservations = await db.RefundReservations.IgnoreQueryFilters()
            .Where(rr => rr.TenantId == tid).ToListAsync();
        Assert.Equal(2, reservations.Count);
        Assert.Equal(originalItem.LineTotal, reservations.Sum(rr => rr.ReservedAmount));
        var credit = Assert.Single(reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.ExchangeCredit);
        Assert.Equal(1200.00m, credit.ReservedAmount);
        var leftover = Assert.Single(reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.Refund);
        Assert.Equal(1160.00m, leftover.ReservedAmount);

        var stock = await db.InventoryStocks.IgnoreQueryFilters()
            .SingleAsync(s => s.ProductVariantId == originalItem.ProductVariantId);
        // Started at 10 (seed default), both returned units reversed back in full.
        Assert.Equal(12m, stock.QuantityOnHand);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task TwoLines_FirstFullyCredited_SecondStraddles_NoAdditionalPaymentEverNeeded()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // C4 A03 (2026-12-04): before this fix, whole-unit snapping could leave
        // actualCreditApplied BELOW min(R, G) even while R > G overall, which
        // meant customerOwes (driven off G) and leftoverOwed (driven off R)
        // could BOTH be positive at once - this exact scenario used to require
        // the customer to pay AND receive a refund in the same exchange. Now
        // that ExchangeCreditApplied = min(R, G) exactly, customerOwes and
        // leftoverOwed are provably mutually exclusive (see Handle() step 7):
        // whenever R > G, customerOwes is always exactly 0. This test
        // demonstrates the new multi-line straddle (one line fully credited,
        // the next line's reservation split) and asserts that invariant
        // directly, rather than the old (now-impossible) combined-shortfall.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[]
        {
            new SeedLine(1m, 1000m, 0m),
            new SeedLine(1m, 1000m, 0m)
        });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 1500m, gstRate: 0m);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput>
            {
                new() { SaleItemId = ids[0], ReturnQuantity = 1m },
                new() { SaleItemId = ids[1], ReturnQuantity = 1m }
            },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Multi-line straddle, R > G",
            LeftoverRefundMode = PaymentMode.Cash
            // No Payments: customerOwes = min(R,G) applied in full against G = 0.
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(2000.00m, result.Data!.ReturnValue);
        Assert.Equal(1500.00m, result.Data!.ReplacementSaleGrandTotal);
        Assert.Equal(1500.00m, result.Data!.ExchangeCreditApplied);
        Assert.Equal(0m, result.Data!.AmountCustomerPaid);
        Assert.Equal(500.00m, result.Data!.AmountRefundedToCustomer);
        Assert.Equal(PaymentMode.Cash, result.Data!.LeftoverRefundMode);
        // The invariant this test exists to demonstrate: R > G here, yet
        // AmountCustomerPaid (customerOwes) is exactly 0 - never simultaneously
        // positive alongside AmountRefundedToCustomer (leftoverOwed) > 0.
        Assert.True(result.Data!.AmountCustomerPaid == 0m || result.Data!.AmountRefundedToCustomer == 0m);

        db.ChangeTracker.Clear();

        var saleReturn = await db.SaleReturns.IgnoreQueryFilters().SingleAsync(r => r.TenantId == tid);
        Assert.Equal(ReturnStatus.Completed, saleReturn.Status);
        Assert.Equal(2000.00m, saleReturn.TotalRefundableAmount);

        var exchangeTx = await db.ExchangeTransactions.IgnoreQueryFilters().SingleAsync(e => e.TenantId == tid);
        Assert.Equal(1500.00m, exchangeTx.ExchangeCreditApplied);
        Assert.NotNull(exchangeTx.ReplacementSaleId);

        var replacementSale = await db.Sales.IgnoreQueryFilters().SingleAsync(s => s.Id == exchangeTx.ReplacementSaleId);
        Assert.Equal(1500.00m, replacementSale.GrandTotal);

        // Sale-side: the replacement is tendered ENTIRELY by ExchangeCredit -
        // no extra Cash tender, unlike the G>R test, since customerOwes = 0.
        var splits = await db.PaymentSplits.IgnoreQueryFilters()
            .Where(p => p.Payment.SaleId == replacementSale.Id).ToListAsync();
        var creditSplit = Assert.Single(splits, s => s.PaymentMode == PaymentMode.ExchangeCredit);
        Assert.Equal(1500.00m, creditSplit.Amount);
        Assert.Equal(saleReturn.Id, creditSplit.ExchangeSaleReturnId);
        Assert.DoesNotContain(splits, s => s.PaymentMode == PaymentMode.Cash);

        // Return-side: line 1 fully credited (unsplit reservation); line 2's
        // reservation splits into credit + leftover.
        var line1Item = await db.SaleReturnItems.IgnoreQueryFilters().SingleAsync(ri => ri.OriginalSaleItemId == ids[0]);
        var line2Item = await db.SaleReturnItems.IgnoreQueryFilters().SingleAsync(ri => ri.OriginalSaleItemId == ids[1]);

        var reservations = await db.RefundReservations.IgnoreQueryFilters()
            .Where(rr => rr.TenantId == tid).ToListAsync();
        Assert.Equal(3, reservations.Count);

        var line1Reservation = Assert.Single(reservations, rr => rr.SaleReturnItemId == line1Item.Id);
        Assert.Equal(1000.00m, line1Reservation.ReservedAmount);
        Assert.Equal(RefundReservationAllocationKind.ExchangeCredit, line1Reservation.AllocationKind);

        var line2Reservations = reservations.Where(rr => rr.SaleReturnItemId == line2Item.Id).ToList();
        Assert.Equal(2, line2Reservations.Count);
        var line2Credit = Assert.Single(line2Reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.ExchangeCredit);
        Assert.Equal(500.00m, line2Credit.ReservedAmount);
        var line2Leftover = Assert.Single(line2Reservations, rr => rr.AllocationKind == RefundReservationAllocationKind.Refund);
        Assert.Equal(500.00m, line2Leftover.ReservedAmount);

        var refundTxs = await db.RefundTransactions.IgnoreQueryFilters()
            .Where(t => t.SaleReturnId == saleReturn.Id).ToListAsync();
        Assert.Equal(3, refundTxs.Count);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.ExchangeCredit && t.RefundAmount == 1000.00m);
        Assert.Contains(refundTxs, t => t.RefundMode == PaymentMode.ExchangeCredit && t.RefundAmount == 500.00m);
        var cashTx = Assert.Single(refundTxs, t => t.RefundMode == PaymentMode.Cash);
        Assert.Equal(500.00m, cashTx.RefundAmount);
        Assert.Equal(RefundConfirmationStatus.Confirmed, cashTx.ConfirmationStatus);
        Assert.NotNull(cashTx.ShiftId);

        await tx.RollbackAsync();
    }

    /// <summary>Shared by the two failure tests below: counts, scoped to this
    /// test's own tenant (and therefore to this one attempted exchange - each
    /// test uses a fresh tenant), across every table A03 could possibly write to.</summary>
    private static async Task<(int Sales, int SaleReturns, int Reservations, int RefundTxs, int ExchangeTxs, int Splits)>
        CountFinancialRowsAsync(BoutiqueDbContext db, Guid tid)
        => (
            await db.Sales.IgnoreQueryFilters().CountAsync(s => s.TenantId == tid),
            await db.SaleReturns.IgnoreQueryFilters().CountAsync(r => r.TenantId == tid),
            await db.RefundReservations.IgnoreQueryFilters().CountAsync(rr => rr.TenantId == tid),
            await db.RefundTransactions.IgnoreQueryFilters().CountAsync(t => t.TenantId == tid),
            await db.ExchangeTransactions.IgnoreQueryFilters().CountAsync(e => e.TenantId == tid),
            await db.PaymentSplits.IgnoreQueryFilters().CountAsync(p => p.TenantId == tid));

    [PostgreSqlC1Fact]
    public async Task RGreaterThanG_MissingLeftoverRefundMode_FailsWithNoSideEffects()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // R > G (2000 > 1500): leftoverOwed = 500 has no refund mode to apply it to.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[]
        {
            new SeedLine(1m, 1000m, 0m),
            new SeedLine(1m, 1000m, 0m)
        });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 1500m, gstRate: 0m);

        db.ChangeTracker.Clear();
        var before = await CountFinancialRowsAsync(db, tid);
        Assert.Equal(1, before.Sales); // just the original seeded sale so far

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput>
            {
                new() { SaleItemId = ids[0], ReturnQuantity = 1m },
                new() { SaleItemId = ids[1], ReturnQuantity = 1m }
            },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "R>G - missing leftover mode"
            // LeftoverRefundMode intentionally omitted.
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.False(result.IsSuccess);

        db.ChangeTracker.Clear();
        var after = await CountFinancialRowsAsync(db, tid);
        // No replacement sale and nothing exchange/return-related was created -
        // the Sales count stays at exactly the one original seeded sale.
        Assert.Equal(before, after);
        Assert.Equal(1, after.Sales);
        Assert.Equal(0, after.SaleReturns);
        Assert.Equal(0, after.Reservations);
        Assert.Equal(0, after.RefundTxs);
        Assert.Equal(0, after.ExchangeTxs);
        Assert.Equal(0, after.Splits);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task GGreaterThanR_MissingAdditionalPayment_FailsWithNoSideEffects()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // G > R (177 > 100): customerOwes = 77 is required but no payment is supplied.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(1m, 100m, 0m) });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 150m, gstRate: 18m);

        db.ChangeTracker.Clear();
        var before = await CountFinancialRowsAsync(db, tid);
        Assert.Equal(1, before.Sales);

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "G>R - missing additional payment"
            // Payments intentionally omitted.
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.False(result.IsSuccess);

        db.ChangeTracker.Clear();
        var after = await CountFinancialRowsAsync(db, tid);
        Assert.Equal(before, after);
        Assert.Equal(1, after.Sales);
        Assert.Equal(0, after.SaleReturns);
        Assert.Equal(0, after.Reservations);
        Assert.Equal(0, after.RefundTxs);
        Assert.Equal(0, after.ExchangeTxs);
        Assert.Equal(0, after.Splits);

        await tx.RollbackAsync();
    }

    // ------------------------------------------------------------------
    // C4 A03 (task #112) - Idempotency-Key / OperationKey wiring, mirroring
    // CompleteSale_Handler's established pattern and Dcore2ConcurrencyTests'
    // established concurrency-test shape.
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task SameOperationKey_SameRequest_SecondCallReplaysWithoutDuplicatePosting()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(1m, 100m, 0m) });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 100m, gstRate: 0m);
        var operationKey = "exchange-replay-" + Guid.NewGuid().ToString("N")[..8];

        var cmd = new ProcessExchange_Command
        {
            OperationKey = operationKey,
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Idempotency replay test"
        };

        var first = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);
        Assert.False(first.Data!.IsReplay);

        db.ChangeTracker.Clear();
        var afterFirst = await CountFinancialRowsAsync(db, tid);
        Assert.Equal(1, afterFirst.SaleReturns);
        Assert.Equal(1, afterFirst.ExchangeTxs);

        // Re-submit the EXACT same command (same OperationKey, same fields) -
        // models a client retrying after a dropped response.
        var second = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);
        Assert.True(second.IsSuccess, second.Error);
        Assert.True(second.Data!.IsReplay);
        Assert.Equal(first.Data!.SaleReturnId, second.Data!.SaleReturnId);
        Assert.Equal(first.Data!.ReplacementSaleId, second.Data!.ReplacementSaleId);
        Assert.Equal(first.Data!.ExchangeCreditApplied, second.Data!.ExchangeCreditApplied);

        db.ChangeTracker.Clear();
        var afterSecond = await CountFinancialRowsAsync(db, tid);
        // No duplicate rows anywhere - the replay short-circuits before touching
        // Sales/SaleReturns/Reservations/RefundTransactions/ExchangeTransactions again.
        Assert.Equal(afterFirst, afterSecond);

        var postedOps = await db.PostedOperations.IgnoreQueryFilters()
            .Where(p => p.TenantId == tid && p.OperationKey == operationKey).ToListAsync();
        Assert.Single(postedOps); // one claim row, not one per call

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task SameOperationKey_DifferentRequestBody_SecondCallConflictsWithNoSideEffects()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(1m, 100m, 0m) });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 100m, gstRate: 0m);
        var operationKey = "exchange-conflict-" + Guid.NewGuid().ToString("N")[..8];

        var first = await BuildHandler(db, tenant, user).Handle(new ProcessExchange_Command
        {
            OperationKey = operationKey,
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Original request"
        }, CancellationToken.None);
        Assert.True(first.IsSuccess, first.Error);

        db.ChangeTracker.Clear();
        var afterFirst = await CountFinancialRowsAsync(db, tid);

        // Same key, but ReturnReason differs - the fingerprint no longer
        // matches, so this must be rejected as a conflict, not replayed.
        var second = await BuildHandler(db, tenant, user).Handle(new ProcessExchange_Command
        {
            OperationKey = operationKey,
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "A different request body reusing the same key"
        }, CancellationToken.None);

        Assert.False(second.IsSuccess);
        Assert.Equal("operation_key_conflict", second.Code);

        db.ChangeTracker.Clear();
        var afterSecond = await CountFinancialRowsAsync(db, tid);
        Assert.Equal(afterFirst, afterSecond); // the rejected second call created nothing

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Concurrent_SameOperationKey_SameRequest_PostsExactlyOnce()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        var tenant1 = NewTenant(tid); // separate TenantContext per connection, same convention as the stock race above
        var tenant2 = NewTenant(tid);

        await using (var seedDb = NewDb(cs, tenant1))
        {
            var seedUser = new TestUserContext();
            await TestShifts.EnsureOpenAsync(seedDb, tid, seedUser.UserId);
        }

        TenantContext seedTenant = NewTenant(tid);
        List<Guid> ids;
        Guid saleId;
        Guid replacementVariantId;
        await using (var seedDb = NewDb(cs, seedTenant))
        {
            (saleId, ids) = await SeedPostedSale(seedDb, tid, new[] { new SeedLine(1m, 100m, 0m) });
            replacementVariantId = await SeedReplacementVariant(seedDb, tid, sellingPrice: 100m, gstRate: 0m);
        }

        var operationKey = "exchange-race-" + Guid.NewGuid().ToString("N")[..8];
        var cmd = new ProcessExchange_Command
        {
            OperationKey = operationKey,
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Concurrent same-key retry"
        };

        // Two independent connections submit the IDENTICAL request with the
        // SAME OperationKey at the same time - models a real double-click or
        // network-retry race, not just a sequential replay.
        var task1 = RunExchangeOnOwnConnection(cs, tenant1, cmd);
        var task2 = RunExchangeOnOwnConnection(cs, tenant2, cmd);
        var results = await Task.WhenAll(task1, task2);

        Assert.All(results, r => Assert.True(r.IsSuccess, r.Error));
        // Exactly one of the two actually posted; the other replayed the winner's stored response.
        Assert.Single(results, r => !r.Data!.IsReplay);
        Assert.Single(results, r => r.Data!.IsReplay);
        Assert.Equal(results[0].Data!.SaleReturnId, results[1].Data!.SaleReturnId);
        Assert.Equal(results[0].Data!.ReplacementSaleId, results[1].Data!.ReplacementSaleId);

        await using var verifyDb = NewDb(cs, NewTenant(tid));
        Assert.Equal(1, await verifyDb.SaleReturns.IgnoreQueryFilters().CountAsync(r => r.TenantId == tid));
        Assert.Equal(1, await verifyDb.ExchangeTransactions.IgnoreQueryFilters().CountAsync(e => e.TenantId == tid));
        Assert.Equal(1, await verifyDb.PostedOperations.IgnoreQueryFilters()
            .CountAsync(p => p.TenantId == tid && p.OperationKey == operationKey));

        var stock = await verifyDb.InventoryStocks.IgnoreQueryFilters()
            .SingleAsync(s => s.TenantId == tid && s.ProductVariantId == replacementVariantId);
        // Only ONE unit sold despite two concurrent attempts - proof the
        // second call never re-ran the business logic, only replayed.
        Assert.Equal(9m, stock.QuantityOnHand); // seed default 10, minus 1
    }

    // ------------------------------------------------------------------
    // Server-authoritative quotation: ProcessExchangePage.tsx's client-side
    // preview (calculateSale()) explicitly documents that "a reconciliation
    // error can still surface on submit... (price changed between preview
    // and submit, etc.), in which case the cashier adjusts the tender and
    // retries." This proves that path is real: the server always recomputes
    // G from the replacement variant's CURRENT database price - never from
    // anything the client sends - so a stale client-side preview is caught
    // and rejected, not silently accepted.
    // ------------------------------------------------------------------

    [PostgreSqlC1Fact]
    public async Task StalePreviewPrice_ServerRecomputesG_RejectsNoLongerReconcilingTender()
    {
        var cs = GetCs(); var tid = Guid.NewGuid(); var tenant = NewTenant(tid);
        await using var db = NewDb(cs, tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new TestUserContext();
        await TestShifts.EnsureOpenAsync(db, tid, user.UserId);

        // R = 100. Replacement priced at 150 when the cashier's client-side
        // preview ran: previewed customerOwes = min(100,150) subtracted from
        // 150 = 50, so the cashier captured a 50 cash tender matching that
        // preview - exactly what ProcessExchangePage.tsx's calculateSale()
        // would have shown.
        var (saleId, ids) = await SeedPostedSale(db, tid, new[] { new SeedLine(1m, 100m, 0m) });
        var replacementVariantId = await SeedReplacementVariant(db, tid, sellingPrice: 150m, gstRate: 0m);

        // Price changes AFTER the preview but BEFORE this submit reaches the
        // server - e.g. a manager updates the price, or another terminal's
        // price override took effect. The server must price from the current
        // row, not from anything the client assumed.
        var variant = await db.ProductVariants.SingleAsync(v => v.Id == replacementVariantId);
        variant.SellingPrice = 200m;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var cmd = new ProcessExchange_Command
        {
            OriginalSaleId = saleId,
            ReturnItems = new List<ReturnItemInput> { new() { SaleItemId = ids[0], ReturnQuantity = 1m } },
            ReplacementProductVariantId = replacementVariantId,
            ReplacementQuantity = 1m,
            ReturnReason = "Stale client preview test",
            // Sized for the STALE preview (customerOwes = 50), not the real,
            // current customerOwes (100, since G is now 200).
            Payments = new List<CompleteSalePaymentInput>
            {
                new() { PaymentMode = PaymentMode.Cash, Amount = 50m, CashReceived = 50m }
            }
        };

        var result = await BuildHandler(db, tenant, user).Handle(cmd, CancellationToken.None);

        // The server's own fresh calculation (replacementGrandTotal = 200,
        // customerOwes = 100) rejects the stale 50 tender - it never trusts a
        // client-assumed total, so this is not merely declined, it is
        // declined for the CORRECT, server-computed reason.
        Assert.False(result.IsSuccess);
        Assert.Contains("short of the grand total", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("100.00", result.Error); // the server's own customerOwes, not the client's stale 50

        db.ChangeTracker.Clear();
        var after = await CountFinancialRowsAsync(db, tid);
        Assert.Equal(0, after.SaleReturns);
        Assert.Equal(0, after.Reservations);
        Assert.Equal(0, after.RefundTxs);
        Assert.Equal(0, after.ExchangeTxs);
        Assert.Equal(0, after.Splits);
        // Only the one original seeded sale - no replacement sale was ever posted.
        Assert.Equal(1, after.Sales);

        var untouchedVariant = await db.ProductVariants.AsNoTracking().SingleAsync(v => v.Id == replacementVariantId);
        Assert.Equal(200m, untouchedVariant.SellingPrice); // the price change itself is real, not reverted

        await tx.RollbackAsync();
    }
}