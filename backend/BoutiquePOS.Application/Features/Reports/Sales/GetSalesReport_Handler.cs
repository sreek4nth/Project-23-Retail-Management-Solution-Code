// BoutiquePOS.Application/Features/Reports/Sales/GetSalesReport_Handler.cs
// Phase 6 — FINAL. Confirmed entity shapes:
//   Sale: GrandTotal, GstTotal, ItemDiscountTotal, InvoiceDiscountAmount
//   Invoice: GrandTotal, InvoiceDate (DateOnly), SaleId
//   Payment: SaleId, Splits (ICollection<PaymentSplit>)
//   PaymentSplit: PaymentId, PaymentMode, Amount
//   SaleReturn: TotalRefundableAmount, ReturnDate (DateTime), TenantId

using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.Sales;

public class GetSalesReport_Handler
    : IRequestHandler<GetSalesReport_Query, Result<SalesReportResponse>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetSalesReport_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db     = db;
        _tenant = tenant;
    }

    public async Task<Result<SalesReportResponse>> Handle(
        GetSalesReport_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var from     = request.FromDate;
        var to       = request.ToDate;

        if (from > to)
            return Result<SalesReportResponse>.Failure("FromDate must not be later than ToDate.");

        var fromDt = DateTime.SpecifyKind(from.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
        var toDt   = DateTime.SpecifyKind(to.ToDateTime(TimeOnly.MaxValue), DateTimeKind.Utc);

        // ── Sales in range via Invoice.InvoiceDate ────────────────────────────
        var sales = await _db.Sales
            .Where(s => s.TenantId == tenantId
                     && s.VoidedAt == null // C4 P0-5: voided sales are not sales
                     && s.Invoice != null
                     && s.Invoice.InvoiceDate >= from
                     && s.Invoice.InvoiceDate <= to)
            .Select(s => new SaleRow
            {
                SaleId                = s.Id,
                InvoiceDate           = s.Invoice!.InvoiceDate,
                GrandTotal            = s.GrandTotal,
                GstTotal              = s.GstTotal,
                ItemDiscountTotal     = s.ItemDiscountTotal,
                InvoiceDiscountAmount = s.InvoiceDiscountAmount,
            })
            .ToListAsync(cancellationToken);

        var saleIds = sales.Select(s => s.SaleId).ToList();

        // ── Payment splits: Payment.SaleId → Payment.Splits ──────────────────
        var paymentSplits = await _db.Payments
            .Where(p => p.TenantId == tenantId && saleIds.Contains(p.SaleId))
            .SelectMany(p => p.Splits.Select(sp => new PaymentSplitRow
            {
                PaymentMode = sp.PaymentMode.ToString(),
                Amount      = sp.Amount,
            }))
            .ToListAsync(cancellationToken);

        // ── Returns in range ──────────────────────────────────────────────────
        var returns = await _db.SaleReturns
            .Where(r => r.TenantId == tenantId
                     && r.ReturnDate >= fromDt
                     && r.ReturnDate <= toDt)
            .Select(r => new ReturnRow
            {
                ReturnDate            = r.ReturnDate,
                TotalRefundableAmount = r.TotalRefundableAmount,
            })
            .ToListAsync(cancellationToken);

        // ── Aggregates ────────────────────────────────────────────────────────
        var grossRevenue  = sales.Sum(s => s.GrandTotal);
        var totalDiscount = sales.Sum(s => s.ItemDiscountTotal + s.InvoiceDiscountAmount);
        var totalTax      = sales.Sum(s => s.GstTotal);
        var returnValue   = returns.Sum(r => r.TotalRefundableAmount);

        var paymentSplit = paymentSplits
            .GroupBy(p => p.PaymentMode)
            .Select(g => new PaymentModeSplitDto
            {
                PaymentMode = g.Key,
                Count       = g.Count(),
                Amount      = g.Sum(p => p.Amount),
            })
            .OrderByDescending(p => p.Amount)
            .ToList();

        var periodBreakdown = BuildPeriodBreakdown(request.GroupBy, from, to, sales, returns);

        return Result<SalesReportResponse>.Success(new SalesReportResponse
        {
            FromDate        = from,
            ToDate          = to,
            GroupBy         = request.GroupBy,
            InvoiceCount    = sales.Count,
            GrossRevenue    = grossRevenue,
            TotalDiscount   = totalDiscount,
            TotalTax        = totalTax,
            ReturnValue     = returnValue,
            ReturnCount     = returns.Count,
            NetSales        = grossRevenue - returnValue,
            PaymentSplit    = paymentSplit,
            PeriodBreakdown = periodBreakdown,
        });
    }

    private class SaleRow
    {
        public Guid     SaleId                { get; set; }
        public DateOnly InvoiceDate           { get; set; }
        public decimal  GrandTotal            { get; set; }
        public decimal  GstTotal              { get; set; }
        public decimal  ItemDiscountTotal     { get; set; }
        public decimal  InvoiceDiscountAmount { get; set; }
    }

    private class PaymentSplitRow
    {
        public string  PaymentMode { get; set; } = string.Empty;
        public decimal Amount      { get; set; }
    }

    private class ReturnRow
    {
        public DateTime ReturnDate            { get; set; }
        public decimal  TotalRefundableAmount { get; set; }
    }

    private static List<SalesReportPeriodRow> BuildPeriodBreakdown(
        string groupBy, DateOnly from, DateOnly to,
        List<SaleRow> sales, List<ReturnRow> returns)
    {
        var rows = new List<SalesReportPeriodRow>();

        if (groupBy == "Monthly")
        {
            var cursor = new DateOnly(from.Year, from.Month, 1);
            while (cursor <= to)
            {
                var end = new DateOnly(cursor.Year, cursor.Month,
                    DateTime.DaysInMonth(cursor.Year, cursor.Month));
                rows.Add(BuildRow(cursor.ToString("MMM yyyy"), cursor, end, sales, returns));
                cursor = cursor.AddMonths(1);
            }
        }
        else if (groupBy == "Weekly")
        {
            var cursor = from.AddDays(-(((int)from.DayOfWeek + 6) % 7));
            while (cursor <= to)
            {
                var weekEnd  = cursor.AddDays(6);
                var clampEnd = weekEnd > to ? to : weekEnd;
                rows.Add(BuildRow($"{cursor:dd MMM} – {clampEnd:dd MMM yyyy}", cursor, clampEnd, sales, returns));
                cursor = cursor.AddDays(7);
            }
        }
        else
        {
            var cursor = from;
            while (cursor <= to)
            {
                rows.Add(BuildRow(cursor.ToString("yyyy-MM-dd"), cursor, cursor, sales, returns));
                cursor = cursor.AddDays(1);
            }
        }

        return rows.Where(r => r.InvoiceCount > 0 || r.ReturnValue > 0).ToList();
    }

    private static SalesReportPeriodRow BuildRow(
        string label, DateOnly start, DateOnly end,
        List<SaleRow> sales, List<ReturnRow> returns)
    {
        var ps = sales.Where(s => s.InvoiceDate >= start && s.InvoiceDate <= end).ToList();
        var pr = returns.Where(r =>
        {
            var d = DateOnly.FromDateTime(r.ReturnDate.Date);
            return d >= start && d <= end;
        }).ToList();

        var gross    = ps.Sum(s => s.GrandTotal);
        var discount = ps.Sum(s => s.ItemDiscountTotal + s.InvoiceDiscountAmount);
        var tax      = ps.Sum(s => s.GstTotal);
        var ret      = pr.Sum(r => r.TotalRefundableAmount);

        return new SalesReportPeriodRow
        {
            PeriodLabel   = label,
            InvoiceCount  = ps.Count,
            GrossRevenue  = gross,
            TotalDiscount = discount,
            TotalTax      = tax,
            ReturnValue   = ret,
            NetSales      = gross - ret,
        };
    }
}