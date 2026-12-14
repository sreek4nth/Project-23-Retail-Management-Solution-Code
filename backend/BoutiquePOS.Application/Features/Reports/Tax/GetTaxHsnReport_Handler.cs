using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.Tax;

public class GetTaxHsnReport_Handler
    : IRequestHandler<GetTaxHsnReport_Query, Result<TaxHsnReportResponse>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetTaxHsnReport_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<TaxHsnReportResponse>> Handle(
        GetTaxHsnReport_Query request, CancellationToken cancellationToken)
    {
        if (request.FromDate > request.ToDate)
            return Result<TaxHsnReportResponse>.Failure("FromDate must not be later than ToDate.");

        var tenantId = _tenant.TenantId;
        var config = await _db.ShopConfigurations
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
        config ??= new ShopConfiguration();

        // SQL cannot compute the business date, so pre-filter by UTC with a
        // 2-day margin, then apply the exact cutoff rule in memory.
        var fromUtc = DateTime.SpecifyKind(request.FromDate.ToDateTime(TimeOnly.MinValue).AddDays(-2), DateTimeKind.Utc);
        var toUtc   = DateTime.SpecifyKind(request.ToDate.ToDateTime(TimeOnly.MinValue).AddDays(3), DateTimeKind.Utc);

        var sales = await _db.Sales
            .Where(s => s.TenantId == tenantId && s.VoidedAt == null // C4 P0-5: voided sales carry no tax
                     && s.CreatedAt >= fromUtc && s.CreatedAt < toUtc)
            .Select(s => new SaleRow
            {
                CreatedAt = s.CreatedAt,
                Items = s.Items.Select(i => new ItemRow
                {
                    Hsn = i.HsnCodeSnapshot, Rate = i.GstRate, Qty = i.Quantity,
                    Taxable = i.TaxableAmount, Gst = i.GstAmount, Line = i.LineTotal,
                }).ToList(),
            })
            .ToListAsync(cancellationToken);

        var items = sales
            .Where(s =>
            {
                var d = BusinessDayResolver.GetBusinessDate(s.CreatedAt, config);
                return d >= request.FromDate && d <= request.ToDate;
            })
            .SelectMany(s => s.Items)
            .ToList();

        // C4 final run (B.12): net sale returns (ADR-006 D3), by the return's own
        // business date. Exchange returns are excluded, as in the Margin report,
        // and counted; return lines without tax snapshots are counted, not estimated.
        var exchanges = await _db.ExchangeTransactions
            .Where(e => e.TenantId == tenantId
                     && e.SaleReturn.ReturnDate >= fromUtc && e.SaleReturn.ReturnDate < toUtc)
            .Select(e => new { e.SaleReturnId, e.SaleReturn.ReturnDate })
            .ToListAsync(cancellationToken);
        var exchangeIds = exchanges.Select(e => e.SaleReturnId).ToHashSet();
        var excludedExchangeCount = exchanges
            .Where(e =>
            {
                var d = BusinessDayResolver.GetBusinessDate(e.ReturnDate, config);
                return d >= request.FromDate && d <= request.ToDate;
            })
            .Select(e => e.SaleReturnId).Distinct().Count();

        var returns = await _db.SaleReturns
            .Where(r => r.TenantId == tenantId
                     && r.ReturnDate >= fromUtc && r.ReturnDate < toUtc
                     && !exchangeIds.Contains(r.Id))
            .Select(r => new
            {
                r.ReturnDate,
                Items = r.Items.Select(i => new
                {
                    Hsn = i.OriginalSaleItem.HsnCodeSnapshot,
                    Rate = i.GstRateSnapshot ?? i.OriginalSaleItem.GstRate,
                    Qty = i.ReturnQuantity,
                    Taxable = i.TaxableAmountSnapshot,
                    Gst = i.GstAmountSnapshot,
                    Line = i.LineTotal,
                }).ToList(),
            })
            .ToListAsync(cancellationToken);
        var returnLines = returns
            .Where(r =>
            {
                var d = BusinessDayResolver.GetBusinessDate(r.ReturnDate, config);
                return d >= request.FromDate && d <= request.ToDate;
            })
            .SelectMany(r => r.Items)
            .ToList();
        var unknownTaxReturnLineCount = returnLines.Count(r => !r.Taxable.HasValue || !r.Gst.HasValue);
        var knownReturnLines = returnLines
            .Where(r => r.Taxable.HasValue && r.Gst.HasValue)
            .Select(r => new ItemRow
            {
                Hsn = r.Hsn, Rate = r.Rate, Qty = -r.Qty,
                Taxable = -r.Taxable!.Value, Gst = -r.Gst!.Value, Line = -r.Line,
                IsReturn = true,
            })
            .ToList();
        items.AddRange(knownReturnLines);

        var rows = items
            .GroupBy(i => new { Hsn = string.IsNullOrWhiteSpace(i.Hsn) ? "UNSPECIFIED" : i.Hsn!, i.Rate })
            .Select(g => new TaxHsnRow
            {
                HsnCode = g.Key.Hsn, GstRate = g.Key.Rate, LineCount = g.Count(x => !x.IsReturn),
                Quantity = g.Sum(x => x.Qty), TaxableAmount = g.Sum(x => x.Taxable),
                GstAmount = g.Sum(x => x.Gst), LineAmount = g.Sum(x => x.Line),
            })
            .OrderBy(r => r.HsnCode).ThenBy(r => r.GstRate)
            .ToList();

        return Result<TaxHsnReportResponse>.Success(new TaxHsnReportResponse
        {
            FromDate = request.FromDate, ToDate = request.ToDate, Rows = rows,
            TotalTaxableAmount = rows.Sum(r => r.TaxableAmount),
            TotalGstAmount     = rows.Sum(r => r.GstAmount),
            TotalLineAmount    = rows.Sum(r => r.LineAmount),
            ReturnLineCount           = knownReturnLines.Count,
            UnknownTaxReturnLineCount = unknownTaxReturnLineCount,
            ExcludedExchangeCount     = excludedExchangeCount,
        });
    }

    private class SaleRow { public DateTime CreatedAt { get; set; } public List<ItemRow> Items { get; set; } = new(); }
    private class ItemRow
    {
        public string? Hsn { get; set; } public decimal Rate { get; set; } public decimal Qty { get; set; }
        public decimal Taxable { get; set; } public decimal Gst { get; set; } public decimal Line { get; set; }
        public bool IsReturn { get; set; }
    }
}