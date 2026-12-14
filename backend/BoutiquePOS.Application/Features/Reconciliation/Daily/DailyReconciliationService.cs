using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reconciliation.Daily;

public class DailyReconciliationService : IDailyReconciliationService
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public DailyReconciliationService(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<decimal> ComputeExpectedCashAsync(Guid shiftId, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var shift = await _db.Shifts
            .FirstOrDefaultAsync(s => s.Id == shiftId && s.TenantId == tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Shift {shiftId} not found for tenant.");

        var config = await _db.ShopConfigurations
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
        config ??= new ShopConfiguration();

        // C4 P0-6: every cash term is attributed by the persisted ShiftId.
        //
        // Legacy fallback (transition only): rows posted before the P0-6 migration
        // have ShiftId = null. Those are still attributed by the pre-P0-6 inference
        // (same actor + business date within the shift's range, last 30 days) so a
        // shift that was open across the deployment closes correctly. After P0-6 a
        // cash row can no longer be created without a ShiftId (ShiftGuard), so this
        // branch only ever matches pre-migration rows; non-cash rows with a null
        // ShiftId are excluded by the cash filters.
        var todayBusinessDate = BusinessDayResolver.GetBusinessDate(DateTime.UtcNow, config);
        var startBusinessDate = shift.BusinessDate;
        if (todayBusinessDate < startBusinessDate) todayBusinessDate = startBusinessDate;
        var cashierId    = shift.CashierUserId;
        var legacyCutoff = DateTime.UtcNow.AddDays(-30);

        bool Legacy(Guid? rowShiftId, DateTime at) =>
            rowShiftId is null && InBusinessDateRange(at, startBusinessDate, todayBusinessDate, config);

        // --- Manual cash movements (always carried ShiftId) ---
        var paidIn = await _db.CashMovements
            .Where(m => m.TenantId == tenantId
                     && m.ShiftId == shiftId
                     && m.Type == CashMovementType.PaidIn)
            .SumAsync(m => (decimal?)m.Amount, cancellationToken) ?? 0m;

        var paidOut = await _db.CashMovements
            .Where(m => m.TenantId == tenantId
                     && m.ShiftId == shiftId
                     && m.Type == CashMovementType.PaidOut)
            .SumAsync(m => (decimal?)m.Amount, cancellationToken) ?? 0m;

        // --- Sale cash: PaymentSplit -> Payment -> Sale; cash tenders only ---
        var saleCashRows = await (
            from ps in _db.PaymentSplits
            join p  in _db.Payments on ps.PaymentId equals p.Id
            join s  in _db.Sales    on p.SaleId     equals s.Id
            where ps.TenantId == tenantId
               && ps.PaymentMode == PaymentMode.Cash
               && s.TenantId == tenantId
               // C4 P0-5: a voided sale's cash was paid back out of the same drawer.
               && s.VoidedAt == null
               && (s.ShiftId == shiftId
                   || (s.ShiftId == null && s.CashierUserId == cashierId && s.CreatedAt >= legacyCutoff))
            select new { s.ShiftId, s.CreatedAt, ps.Amount }
        ).ToListAsync(cancellationToken);

        var cashSales = saleCashRows
            .Where(r => r.ShiftId == shiftId || Legacy(r.ShiftId, r.CreatedAt))
            .Sum(r => r.Amount);

        // --- Refund cash ---
        // C4 P1-E: only Confirmed refunds affect the cash drawer. Cash is Confirmed
        // the instant it's recorded, so this is a no-op today, but makes the
        // intent explicit and correct if that invariant ever changes.
        var refundRows = await _db.RefundTransactions
            .Where(r => r.TenantId == tenantId
                     && r.RefundMode == PaymentMode.Cash
                     && r.ConfirmationStatus == RefundConfirmationStatus.Confirmed
                     && (r.ShiftId == shiftId
                         || (r.ShiftId == null && r.ProcessedByUserId == cashierId && r.RefundedAt >= legacyCutoff)))
            .Select(r => new { r.ShiftId, r.RefundedAt, r.RefundAmount })
            .ToListAsync(cancellationToken);

        var refundCash = refundRows
            .Where(r => r.ShiftId == shiftId || Legacy(r.ShiftId, r.RefundedAt))
            .Sum(r => r.RefundAmount);

        // --- Collection cash (old dues), excluding reversed rows ---
        var collectionRows = await _db.CustomerCollections
            .Where(c => c.TenantId == tenantId
                     && c.PaymentMode == PaymentMode.Cash
                     && c.ReversedAt == null
                     && (c.ShiftId == shiftId
                         || (c.ShiftId == null && c.CollectedByUserId == cashierId && c.CollectedAt >= legacyCutoff)))
            .Select(c => new { c.ShiftId, c.CollectedAt, c.Amount })
            .ToListAsync(cancellationToken);

        var collectionCash = collectionRows
            .Where(c => c.ShiftId == shiftId || Legacy(c.ShiftId, c.CollectedAt))
            .Sum(c => c.Amount);

        // --- Supplier payment cash ---
        var supplierRows = await _db.SupplierPayments
            .Where(p => p.TenantId == tenantId
                     && p.PaymentMode == PaymentMode.Cash
                     && (p.ShiftId == shiftId
                         || (p.ShiftId == null && p.PostedByUserId == cashierId && p.PostedAt >= legacyCutoff)))
            .Select(p => new { p.ShiftId, p.PostedAt, p.Amount })
            .ToListAsync(cancellationToken);

        var supplierCash = supplierRows
            .Where(p => p.ShiftId == shiftId || Legacy(p.ShiftId, p.PostedAt))
            .Sum(p => p.Amount);

        return shift.OpeningFloat
             + cashSales
             - refundCash
             + collectionCash
             - supplierCash
             + paidIn
             - paidOut;
    }

    public async Task<DailyReconciliationReport> GetDailyReconciliationAsync(
        DateOnly businessDate, Guid storeId, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var config = await _db.ShopConfigurations
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
        config ??= new ShopConfiguration();

        var report = new DailyReconciliationReport
        {
            BusinessDate = businessDate,
            StoreId = storeId,
            TimezoneId = config.TimezoneId,
            CutoffLocal = config.BusinessDayCutoffLocal,
            GeneratedAtUtc = DateTime.UtcNow,
        };

        // Window for coarse DB query (±2 days from business date in UTC)
        var windowStart = DateTime.SpecifyKind(businessDate.ToDateTime(TimeOnly.MinValue).AddDays(-2), DateTimeKind.Utc);
        var windowEnd = DateTime.SpecifyKind(businessDate.ToDateTime(TimeOnly.MaxValue).AddDays(2), DateTimeKind.Utc);

        // 1. OpeningFloat: sum across shifts whose BusinessDate matches and StoreId matches
        var shifts = await _db.Shifts
            .Where(s => s.TenantId == tenantId
                     && s.StoreId == storeId
                     && s.BusinessDate == businessDate)
            .ToListAsync(cancellationToken);

        var openingFloat = shifts.Sum(s => s.OpeningFloat);
        report.Lines.Add(new DailyReconciliationLine("OpeningFloat", openingFloat, "shifts.OpeningFloat"));

        // Per-row business-date attribution: CashSales, RefundCash,
        // CollectionCash, SupplierPaymentCash, PaidIn and PaidOut are each
        // attributed to the business date resolved from the ROW'S OWN timestamp
        // (via BusinessDayResolver - the same basis SalesNet/ReturnsNet/etc.
        // already use below), not to the shift's stamped BusinessDate. ShiftId is
        // still required on a row, and is used only to confirm the row belongs
        // to one of THIS STORE's shifts (tenant/store scope, preserving the
        // C4 P0-6 fix against cross-shift double-counting) - independent of which
        // business date that shift itself opened on. A shift that spans the
        // cutoff therefore reports each movement on the date it actually
        // happened. OpeningFloat and CountedCash (below) are the only lines kept
        // on the shift's own BusinessDate, since they are one-time
        // shift-lifecycle facts with no per-row timestamp of their own.
        var shiftIds = shifts.Select(s => s.Id).ToList();

        var storeShiftIds = (await _db.Shifts
                .Where(s => s.TenantId == tenantId && s.StoreId == storeId)
                .Select(s => s.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        bool OnDay(Guid? rowShiftId, DateTime at) =>
            rowShiftId.HasValue
                ? storeShiftIds.Contains(rowShiftId.Value)
                    && BusinessDayResolver.GetBusinessDate(at, config) == businessDate
                : BusinessDayResolver.GetBusinessDate(at, config) == businessDate;

        // 2. CashSales
        var saleRows = await (
            from ps in _db.PaymentSplits
            join p in _db.Payments on ps.PaymentId equals p.Id
            join s in _db.Sales on p.SaleId equals s.Id
            where ps.TenantId == tenantId
               && ps.PaymentMode == PaymentMode.Cash
               && s.TenantId == tenantId
               && s.VoidedAt == null
               && s.CreatedAt >= windowStart && s.CreatedAt <= windowEnd
               && (s.ShiftId == null || storeShiftIds.Contains(s.ShiftId.Value))
            select new { s.ShiftId, s.CreatedAt, ps.Amount }
        ).ToListAsync(cancellationToken);

        var cashSales = saleRows
            .Where(r => OnDay(r.ShiftId, r.CreatedAt))
            .Sum(r => r.Amount);
        report.Lines.Add(new DailyReconciliationLine("CashSales", cashSales, "payment_splits.Amount WHERE PaymentMode=Cash, by sales.ShiftId"));

        // 3. RefundCash
        // C4 P1-E: only Confirmed refunds affect the cash drawer (see note above).
        var refundRows = await _db.RefundTransactions
            .Where(r => r.TenantId == tenantId
                     && r.RefundMode == PaymentMode.Cash
                     && r.ConfirmationStatus == RefundConfirmationStatus.Confirmed
                     && r.RefundedAt >= windowStart && r.RefundedAt <= windowEnd
                     && (r.ShiftId == null || storeShiftIds.Contains(r.ShiftId.Value)))
            .Select(r => new { r.ShiftId, r.RefundedAt, r.RefundAmount })
            .ToListAsync(cancellationToken);

        var refundCash = refundRows
            .Where(r => OnDay(r.ShiftId, r.RefundedAt))
            .Sum(r => r.RefundAmount);
        report.Lines.Add(new DailyReconciliationLine("RefundCash", refundCash, "refund_transactions.RefundAmount WHERE RefundMode=Cash, by ShiftId"));

        // 4. CollectionCash & 5. CollectionNonCash
        var collectionRows = await _db.CustomerCollections
            .Where(c => c.TenantId == tenantId
                     && c.ReversedAt == null
                     && c.CollectedAt >= windowStart && c.CollectedAt <= windowEnd)
            .Select(c => new { c.CollectedAt, c.Amount, c.PaymentMode })
            .ToListAsync(cancellationToken);

        var dayCollections = collectionRows
            .Where(c => BusinessDayResolver.GetBusinessDate(c.CollectedAt, config) == businessDate)
            .ToList();

        // CollectionCash is a drawer line (shift basis); CollectionNonCash and
        // CollectionsOfOldDues stay on the received-on-business-date basis.
        var collectionCashRows = await _db.CustomerCollections
            .Where(c => c.TenantId == tenantId
                     && c.ReversedAt == null
                     && c.PaymentMode == PaymentMode.Cash
                     && c.CollectedAt >= windowStart && c.CollectedAt <= windowEnd
                     && (c.ShiftId == null || storeShiftIds.Contains(c.ShiftId.Value)))
            .Select(c => new { c.ShiftId, c.CollectedAt, c.Amount })
            .ToListAsync(cancellationToken);
        var collectionCash = collectionCashRows
            .Where(c => OnDay(c.ShiftId, c.CollectedAt))
            .Sum(c => c.Amount);
        var collectionCashReceivedToday = dayCollections
            .Where(c => c.PaymentMode == PaymentMode.Cash)
            .Sum(c => c.Amount);
        var collectionNonCash = dayCollections
            .Where(c => c.PaymentMode != PaymentMode.Cash)
            .Sum(c => c.Amount);

        report.Lines.Add(new DailyReconciliationLine("CollectionCash", collectionCash, "customer_collections.Amount WHERE PaymentMode=Cash, by ShiftId"));
        report.Lines.Add(new DailyReconciliationLine("CollectionNonCash", collectionNonCash, "customer_collections.Amount WHERE PaymentMode!=Cash"));

        // 6. SupplierPaymentCash
        var supplierRows = await _db.SupplierPayments
            .Where(p => p.TenantId == tenantId
                     && p.PaymentMode == PaymentMode.Cash
                     && p.PostedAt >= windowStart && p.PostedAt <= windowEnd
                     && (p.ShiftId == null || storeShiftIds.Contains(p.ShiftId.Value)))
            .Select(p => new { p.ShiftId, p.PostedAt, p.Amount })
            .ToListAsync(cancellationToken);

        var supplierPaymentCash = supplierRows
            .Where(p => OnDay(p.ShiftId, p.PostedAt))
            .Sum(p => p.Amount);
        report.Lines.Add(new DailyReconciliationLine("SupplierPaymentCash", supplierPaymentCash, "supplier_payments.Amount WHERE PaymentMode=Cash, by ShiftId"));

        // 7. PaidIn & 8. PaidOut: manual cash movements of this store's shifts,
        // attributed by CashMovement's own persisted BusinessDate (stamped at
        // insert via BusinessDayResolver - see RecordCashMovement_Handler) rather
        // than the shift's BusinessDate.
        var movements = await _db.CashMovements
            .Where(m => m.TenantId == tenantId
                     && m.BusinessDate == businessDate
                     && storeShiftIds.Contains(m.ShiftId))
            .Select(m => new { m.Type, m.Amount })
            .ToListAsync(cancellationToken);

        var paidIn = movements
            .Where(m => m.Type == CashMovementType.PaidIn)
            .Sum(m => m.Amount);
        var paidOut = movements
            .Where(m => m.Type == CashMovementType.PaidOut)
            .Sum(m => m.Amount);

        report.Lines.Add(new DailyReconciliationLine("PaidIn", paidIn, "cash_movements.Amount WHERE Type=PaidIn, by ShiftId"));
        report.Lines.Add(new DailyReconciliationLine("PaidOut", paidOut, "cash_movements.Amount WHERE Type=PaidOut, by ShiftId"));

        // 9. ExpectedCash (OpeningFloat + CashSales - RefundCash + CollectionCash - SupplierPaymentCash + PaidIn - PaidOut)
        var expectedCash = openingFloat + cashSales - refundCash + collectionCash - supplierPaymentCash + paidIn - paidOut;
        report.Lines.Add(new DailyReconciliationLine("ExpectedCash", expectedCash, "OpeningFloat + CashSales - RefundCash + CollectionCash - SupplierPaymentCash + PaidIn - PaidOut"));

        // 10. CountedCash: sum of non-superseded ShiftClose.CountedCash for the day's shifts
        var closeIds = shifts.Where(s => s.CurrentCloseId.HasValue).Select(s => s.CurrentCloseId!.Value).ToList();
        var countedCash = 0m;
        if (closeIds.Count > 0)
        {
            countedCash = await _db.ShiftCloses
                .Where(c => closeIds.Contains(c.Id))
                .SumAsync(c => (decimal?)c.CountedCash, cancellationToken) ?? 0m;
        }
        report.Lines.Add(new DailyReconciliationLine("CountedCash", countedCash, "shift_closes.CountedCash (latest version per shift)"));

        // 11. Variance: CountedCash - ExpectedCash
        var variance = countedCash - expectedCash;
        report.Lines.Add(new DailyReconciliationLine("Variance", variance, "CountedCash - ExpectedCash"));

        // 12. CreditSalesToday: customer ledger debits from sales on business date
        // C4 P0-5: a void posts a "SaleVoid" row that reverses the sale's debit.
        var creditSalesRows = await _db.CustomerLedgers
            .Where(l => l.TenantId == tenantId
                     && (l.ReferenceType == "Sale" || l.ReferenceType == "SaleVoid")
                     && l.PostedAt >= windowStart && l.PostedAt <= windowEnd)
            .Select(l => new { l.PostedAt, l.AmountDelta })
            .ToListAsync(cancellationToken);

        var creditSalesToday = creditSalesRows
            .Where(l => BusinessDayResolver.GetBusinessDate(l.PostedAt, config) == businessDate)
            .Sum(l => l.AmountDelta);
        report.Lines.Add(new DailyReconciliationLine("CreditSalesToday", creditSalesToday, "customer_ledgers.AmountDelta WHERE ReferenceType IN (Sale, SaleVoid)"));

        // 13. StoreCreditRedeemedToday
        var storeCreditRows = await _db.StoreCreditLedgers
            .Where(l => l.TenantId == tenantId
                     && l.ReferenceType == "Redemption"
                     && l.PostedAt >= windowStart && l.PostedAt <= windowEnd)
            .Select(l => new { l.PostedAt, l.AmountDelta })
            .ToListAsync(cancellationToken);

        var storeCreditRedeemed = storeCreditRows
            .Where(l => BusinessDayResolver.GetBusinessDate(l.PostedAt, config) == businessDate)
            .Sum(l => Math.Abs(l.AmountDelta));
        report.Lines.Add(new DailyReconciliationLine("StoreCreditRedeemedToday", storeCreditRedeemed, "store_credit_ledgers.AmountDelta WHERE ReferenceType=Redemption"));

        // 14. CollectionsOfOldDues: all collections received today
        report.Lines.Add(new DailyReconciliationLine("CollectionsOfOldDues", collectionCashReceivedToday + collectionNonCash, "Total collections received on business date"));

        // 15. ReversalsToday: sum of reversed collection amounts reversed today
        var reversedRows = await _db.CustomerCollections
            .Where(c => c.TenantId == tenantId
                     && c.ReversedAt != null
                     && c.ReversedAt >= windowStart && c.ReversedAt <= windowEnd)
            .Select(c => new { c.ReversedAt, c.Amount })
            .ToListAsync(cancellationToken);

        var reversalsToday = reversedRows
            .Where(c => BusinessDayResolver.GetBusinessDate(c.ReversedAt!.Value, config) == businessDate)
            .Sum(c => c.Amount);
        report.Lines.Add(new DailyReconciliationLine("ReversalsToday", reversalsToday, "customer_collections.Amount WHERE ReversedAt on business date"));

        // 16. ApprovalsConsumedToday: count of approval tokens consumed today
        var tokenRows = await _db.ApprovalTokens
            .Where(t => t.TenantId == tenantId
                     && t.ConsumedAt != null
                     && t.ConsumedAt >= windowStart && t.ConsumedAt <= windowEnd)
            .Select(t => new { t.ConsumedAt })
            .ToListAsync(cancellationToken);

        var approvalsConsumed = tokenRows
            .Count(t => BusinessDayResolver.GetBusinessDate(t.ConsumedAt!.Value, config) == businessDate);
        report.Lines.Add(new DailyReconciliationLine("ApprovalsConsumedToday", approvalsConsumed, "COUNT(approval_tokens WHERE ConsumedAt on business date)"));

        // 17. SalesNet, 18. SalesTax, 19. SalesGross
        var allSales = await _db.Sales
            .Where(s => s.TenantId == tenantId
                     && s.VoidedAt == null
                     && s.CreatedAt >= windowStart && s.CreatedAt <= windowEnd)
            .Select(s => new { s.CreatedAt, s.TaxableTotal, s.GstTotal, s.GrandTotal })
            .ToListAsync(cancellationToken);

        var daySales = allSales
            .Where(s => BusinessDayResolver.GetBusinessDate(s.CreatedAt, config) == businessDate)
            .ToList();

        var salesNet = daySales.Sum(s => s.TaxableTotal);
        var salesTax = daySales.Sum(s => s.GstTotal);
        var salesGross = daySales.Sum(s => s.GrandTotal);

        report.Lines.Add(new DailyReconciliationLine("SalesNet", salesNet, "sales.TaxableTotal"));
        report.Lines.Add(new DailyReconciliationLine("SalesTax", salesTax, "sales.GstTotal"));
        report.Lines.Add(new DailyReconciliationLine("SalesGross", salesGross, "sales.GrandTotal"));

        // 20-22. Returns on the same basis as sales (C4 P0-1 correction).
        //   ReturnsGross = SUM(sale_returns.TotalRefundableAmount) - from the P0-1
        //                  correction onward this is the allocated posted value incl. GST.
        //   ReturnsTax   = SUM(sale_return_items.GstAmountSnapshot) (0 for legacy rows
        //                  without a snapshot, whose header total was already net).
        //   ReturnsNet   = ReturnsGross - ReturnsTax (taxable value, comparable to SalesNet).
        var allReturns = await _db.SaleReturns
            .Where(r => r.TenantId == tenantId
                     && r.ReturnDate >= windowStart && r.ReturnDate <= windowEnd)
            .Select(r => new
            {
                r.ReturnDate,
                r.TotalRefundableAmount,
                Gst = r.Items.Sum(i => i.GstAmountSnapshot ?? 0m)
            })
            .ToListAsync(cancellationToken);

        var dayReturns = allReturns
            .Where(r => BusinessDayResolver.GetBusinessDate(r.ReturnDate, config) == businessDate)
            .ToList();
        var returnsGross = dayReturns.Sum(r => r.TotalRefundableAmount);
        var returnsTax   = dayReturns.Sum(r => r.Gst);
        var returnsNet   = returnsGross - returnsTax;
        report.Lines.Add(new DailyReconciliationLine("ReturnsNet", returnsNet, "sale_returns.TotalRefundableAmount - SUM(sale_return_items.GstAmountSnapshot)"));
        report.Lines.Add(new DailyReconciliationLine("ReturnsTax", returnsTax, "SUM(sale_return_items.GstAmountSnapshot)"));
        report.Lines.Add(new DailyReconciliationLine("ReturnsGross", returnsGross, "sale_returns.TotalRefundableAmount"));

        // 23-25. Net of returns (published Golden Day: net revenue, tax, net trade value).
        report.Lines.Add(new DailyReconciliationLine("NetRevenue", salesNet - returnsNet, "SalesNet - ReturnsNet"));
        report.Lines.Add(new DailyReconciliationLine("NetTax", salesTax - returnsTax, "SalesTax - ReturnsTax"));
        report.Lines.Add(new DailyReconciliationLine("NetTrade", salesGross - returnsGross, "SalesGross - ReturnsGross"));

        // 26-27. C4 P0-5: voided sales (excluded from every line above), shown so the
        // reversal is visible on the day it happened.
        var voidRows = await _db.SaleVoids
            .Where(v => v.TenantId == tenantId && v.VoidedAt >= windowStart && v.VoidedAt <= windowEnd)
            .Select(v => new { v.VoidedAt, v.GrandTotal })
            .ToListAsync(cancellationToken);
        var dayVoids = voidRows
            .Where(v => BusinessDayResolver.GetBusinessDate(v.VoidedAt, config) == businessDate)
            .ToList();
        report.Lines.Add(new DailyReconciliationLine("VoidedSalesCount", dayVoids.Count, "COUNT(sale_voids WHERE VoidedAt on business date)"));
        report.Lines.Add(new DailyReconciliationLine("VoidedSalesGross", dayVoids.Sum(v => v.GrandTotal), "sale_voids.GrandTotal (excluded from SalesGross)"));

        return report;
    }

    private static bool InBusinessDateRange(
        DateTime utcInstant, DateOnly start, DateOnly end, ShopConfiguration config)
    {
        var d = BusinessDayResolver.GetBusinessDate(utcInstant, config);
        return d >= start && d <= end;
    }
}
