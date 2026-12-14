using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.Margin;

public class GetMarginReport_Handler
    : IRequestHandler<GetMarginReport_Query, Result<MarginReportResponse>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public GetMarginReport_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<MarginReportResponse>> Handle(
        GetMarginReport_Query request,
        CancellationToken cancellationToken)
    {
        if (request.FromDate > request.ToDate)
            return Result<MarginReportResponse>.Failure(
                "FromDate must not be later than ToDate.");

        var tenantId = _tenant.TenantId;

        var config = await _db.ShopConfigurations
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);

        config ??= new ShopConfiguration();

        var fromUtc = DateTime.SpecifyKind(
            request.FromDate.ToDateTime(TimeOnly.MinValue).AddDays(-2),
            DateTimeKind.Utc);

        var toUtc = DateTime.SpecifyKind(
            request.ToDate.ToDateTime(TimeOnly.MinValue).AddDays(3),
            DateTimeKind.Utc);

        var exchanges = await _db.ExchangeTransactions
            .Where(e => e.TenantId == tenantId
                     && e.SaleReturn.ReturnDate >= fromUtc
                     && e.SaleReturn.ReturnDate < toUtc)
            .Select(e => new
            {
                e.SaleReturnId,
                e.SaleReturn.ReturnDate
            })
            .ToListAsync(cancellationToken);

        var exchangeIds = exchanges
            .Select(e => e.SaleReturnId)
            .ToHashSet();

        var excludedExchangeCount = exchanges
            .Where(e =>
            {
                var date = BusinessDayResolver.GetBusinessDate(e.ReturnDate, config);
                return date >= request.FromDate && date <= request.ToDate;
            })
            .Select(e => e.SaleReturnId)
            .Distinct()
            .Count();

        var sales = await _db.Sales
            .Where(s => s.TenantId == tenantId
                     && s.VoidedAt == null // C4 P0-5: voided sales are not sales
                     && s.CreatedAt >= fromUtc
                     && s.CreatedAt < toUtc)
            .Select(s => new
            {
                s.CreatedAt,
                Items = s.Items.Select(i => new
                {
                    i.TaxableAmount,
                    i.Quantity,
                    i.UnitCostSnapshot
                }).ToList()
            })
            .ToListAsync(cancellationToken);

        var saleItems = sales
            .Where(s =>
            {
                var date = BusinessDayResolver.GetBusinessDate(s.CreatedAt, config);
                return date >= request.FromDate && date <= request.ToDate;
            })
            .SelectMany(s => s.Items)
            .ToList();

        var returns = await _db.SaleReturns
            .Where(r => r.TenantId == tenantId
                     && r.ReturnDate >= fromUtc
                     && r.ReturnDate < toUtc
                     && !exchangeIds.Contains(r.Id))
            .Select(r => new
            {
                r.ReturnDate,
                Items = r.Items.Select(i => new
                {
                    i.TaxableAmountSnapshot,
                    i.ReturnQuantity,
                    i.UnitCostSnapshot
                }).ToList()
            })
            .ToListAsync(cancellationToken);

        var returnItems = returns
            .Where(r =>
            {
                var date = BusinessDayResolver.GetBusinessDate(r.ReturnDate, config);
                return date >= request.FromDate && date <= request.ToDate;
            })
            .SelectMany(r => r.Items)
            .ToList();

        var unknownTaxableReturnCount =
            returnItems.Count(i => !i.TaxableAmountSnapshot.HasValue);

        var unknownCostCount =
            saleItems.Count(i => !i.UnitCostSnapshot.HasValue)
            + returnItems.Count(i => !i.UnitCostSnapshot.HasValue);

        var knownSaleItems = saleItems
            .Where(i => i.UnitCostSnapshot.HasValue)
            .ToList();

        var knownReturnItems = returnItems
            .Where(i => i.UnitCostSnapshot.HasValue
                     && i.TaxableAmountSnapshot.HasValue)
            .ToList();

        var knownRevenue =
            knownSaleItems.Sum(i => i.TaxableAmount)
            - knownReturnItems.Sum(i => i.TaxableAmountSnapshot!.Value);

        var knownCogs =
            knownSaleItems.Sum(i => i.Quantity * i.UnitCostSnapshot!.Value)
            - knownReturnItems.Sum(i =>
                i.ReturnQuantity * i.UnitCostSnapshot!.Value);

        var knownMargin = knownRevenue - knownCogs;

        var netRevenue = unknownTaxableReturnCount == 0 && excludedExchangeCount == 0
            ? saleItems.Sum(i => i.TaxableAmount)
              - returnItems.Sum(i => i.TaxableAmountSnapshot!.Value)
            : (decimal?)null;

        var totalMarginIsComplete =
            unknownCostCount == 0
            && unknownTaxableReturnCount == 0
            && excludedExchangeCount == 0;

        return Result<MarginReportResponse>.Success(
            new MarginReportResponse
            {
                FromDate = request.FromDate,
                ToDate = request.ToDate,
                NetTaxableRevenue = netRevenue,
                KnownCostTaxableRevenue = knownRevenue,
                KnownCostOfGoodsSold = knownCogs,
                KnownCostMargin = knownMargin,
                TotalMargin = totalMarginIsComplete ? knownMargin : null,
                UnknownCostLineCount = unknownCostCount,
                UnknownTaxableReturnLineCount = unknownTaxableReturnCount,
                ExcludedExchangeCount = excludedExchangeCount
            });
    }
}
