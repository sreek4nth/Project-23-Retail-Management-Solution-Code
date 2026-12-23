// BoutiquePOS.Application/Features/Reports/Dashboard/GetDashboardSummary_Handler.cs
// Phase 6 — Uses exact entity shapes confirmed from source:
//   Invoice: GrandTotal, InvoiceDate (DateOnly)
//   SaleReturn: TotalRefundableAmount, ReturnDate (DateTime)

using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.Dashboard;

public class GetDashboardSummary_Handler
    : IRequestHandler<GetDashboardSummary_Query, Result<DashboardSummaryResponse>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetDashboardSummary_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db     = db;
        _tenant = tenant;
        _user   = user;
    }

    public async Task<Result<DashboardSummaryResponse>> Handle(
        GetDashboardSummary_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        // W5.1-0a (GAP-W5-001): sales and returns of the user's shops only, unless the user may see every shop.
        var scope = await LegacyReportScope.ForAsync(_db, tenantId, _user, cancellationToken);
        var all = scope.Everything;
        var ids = scope.ShopIds.ToList();   // a List, so EF translates Contains
        var unassigned = scope.IncludeUnassigned;

        // ── IST-aware date boundaries ─────────────────────────────────────────
        var istZone    = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        var istNow     = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, istZone);
        var today      = DateOnly.FromDateTime(istNow);
        var weekStart  = today.AddDays(-(int)istNow.DayOfWeek);
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        // ── Product & customer counts ─────────────────────────────────────────
        var totalProducts = await _db.Products
            .Where(p => p.TenantId == tenantId && p.IsActive)
            .CountAsync(cancellationToken);

        var totalCustomers = await _db.Customers
            .Where(c => c.TenantId == tenantId && c.IsActive)
            .CountAsync(cancellationToken);

        // ── Month invoices (InvoiceDate is DateOnly on Invoice; exclude voided sales) ──
        var monthInvoices = await (
            from i in _db.Invoices
            join s in _db.Sales on i.SaleId equals s.Id
            where i.TenantId == tenantId && i.InvoiceDate >= monthStart && s.VoidedAt == null
                  && (all || (s.ShopId != null && ids.Contains(s.ShopId.Value)) || (unassigned && s.ShopId == null))
            select new { i.InvoiceDate, i.GrandTotal }
        ).ToListAsync(cancellationToken);

        var todayInvoices = monthInvoices.Where(i => i.InvoiceDate == today).ToList();
        var weekInvoices  = monthInvoices.Where(i => i.InvoiceDate >= weekStart).ToList();

        // ── Low-stock count ───────────────────────────────────────────────────
        var lowStockCount = await _db.InventoryStocks
            .Where(s => s.TenantId == tenantId)
            .Join(
                _db.LowStockConfigurations.Where(l => l.TenantId == tenantId),
                s => s.ProductVariantId,
                l => l.ProductVariantId,
                (s, l) => new { s.QuantityOnHand, l.ThresholdQuantity })
            .CountAsync(x => x.QuantityOnHand <= x.ThresholdQuantity, cancellationToken);

        // ── Return impact (SaleReturn.ReturnDate is DateTime, TotalRefundableAmount) ──
        var monthStartDt = DateTime.SpecifyKind(monthStart.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
        var monthReturns = await _db.SaleReturns
            .Where(r => r.TenantId == tenantId && r.ReturnDate >= monthStartDt)
            .Where(r => all
                        || (r.ShopId != null && ids.Contains(r.ShopId.Value))
                        || (r.ShopId == null && r.OriginalSale.ShopId != null && ids.Contains(r.OriginalSale.ShopId.Value))
                        || (unassigned && r.ShopId == null && r.OriginalSale.ShopId == null))
            .Select(r => new { r.TotalRefundableAmount })
            .ToListAsync(cancellationToken);

        var monthReturnValue = monthReturns.Sum(r => r.TotalRefundableAmount);
        var monthGross       = monthInvoices.Sum(i => i.GrandTotal);

        var response = new DashboardSummaryResponse
        {
            TotalActiveProducts  = totalProducts,
            TotalActiveCustomers = totalCustomers,

            TodaySales        = todayInvoices.Sum(i => i.GrandTotal),
            TodayInvoiceCount = todayInvoices.Count,

            WeekSales        = weekInvoices.Sum(i => i.GrandTotal),
            WeekInvoiceCount = weekInvoices.Count,

            MonthSales        = monthGross,
            MonthInvoiceCount = monthInvoices.Count,

            LowStockAlertCount = lowStockCount,

            MonthReturnCount = monthReturns.Count,
            MonthReturnValue = monthReturnValue,
            MonthNetSales    = monthGross - monthReturnValue,
            LimitedToYourShops = !all,
        };

        return Result<DashboardSummaryResponse>.Success(response);
    }
}