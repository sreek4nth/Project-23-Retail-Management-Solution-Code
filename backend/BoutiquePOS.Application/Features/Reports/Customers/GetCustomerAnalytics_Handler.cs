// BoutiquePOS.Application/Features/Reports/Customers/GetCustomerAnalytics_Handler.cs
// Phase 6 — Fixed with confirmed entity shapes:
//   Sale.CustomerId (nullable Guid), Sale.Customer navigation
//   Sale.Invoice.InvoiceDate (DateOnly) for date filter
//   Sale.GrandTotal for spend (not Invoice.GrandTotal — both are the same value,
//   but Sale is already loaded via the join)

using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.Customers;

public class GetCustomerAnalytics_Handler
    : IRequestHandler<GetCustomerAnalytics_Query, Result<CustomerAnalyticsResponse>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetCustomerAnalytics_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db     = db;
        _tenant = tenant;
    }

    public async Task<Result<CustomerAnalyticsResponse>> Handle(
        GetCustomerAnalytics_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var from     = request.FromDate;
        var to       = request.ToDate;
        var topN     = request.TopN > 0 ? request.TopN : 10;

        // ── Sales linked to a customer, filtered by InvoiceDate ───────────────
        var linkedSales = await _db.Sales
            .Where(s => s.TenantId == tenantId
                     && s.VoidedAt == null // C4 P0-5
                     && s.CustomerId != null
                     && s.Invoice != null
                     && s.Invoice.InvoiceDate >= from
                     && s.Invoice.InvoiceDate <= to)
            .Select(s => new LinkedSaleRow
            {
                CustomerId   = s.CustomerId!.Value,
                CustomerName = s.Customer!.Name,
                MobileNumber = s.Customer!.MobileNumber,
                InvoiceDate  = s.Invoice!.InvoiceDate,
                GrandTotal   = s.GrandTotal,
            })
            .ToListAsync(cancellationToken);

        if (!linkedSales.Any())
        {
            return Result<CustomerAnalyticsResponse>.Success(new CustomerAnalyticsResponse
            {
                FromDate = from,
                ToDate   = to,
            });
        }

        // ── Aggregate per customer ────────────────────────────────────────────
        var customerGroups = linkedSales
            .GroupBy(s => s.CustomerId)
            .Select(g =>
            {
                var count    = g.Count();
                var spend    = g.Sum(s => s.GrandTotal);
                var avg      = count > 0 ? spend / count : 0;
                var lastDate = g.Max(s => s.InvoiceDate);
                var first    = g.First();

                return new CustomerAnalyticsItem
                {
                    CustomerId          = first.CustomerId.ToString(),
                    CustomerName        = first.CustomerName,
                    MobileNumber        = first.MobileNumber,
                    InvoiceCount        = count,
                    TotalSpend          = spend,
                    AverageInvoiceValue = Math.Round(avg, 2),
                    LastPurchaseDate    = lastDate,
                    IsRepeat            = count >= 2,
                };
            })
            .ToList();

        var topCustomers = customerGroups
            .OrderByDescending(c => c.TotalSpend)
            .Take(topN)
            .ToList();

        var repeatCustomers = customerGroups
            .Where(c => c.IsRepeat)
            .OrderByDescending(c => c.InvoiceCount)
            .Take(topN)
            .ToList();

        return Result<CustomerAnalyticsResponse>.Success(new CustomerAnalyticsResponse
        {
            FromDate                    = from,
            ToDate                      = to,
            TotalCustomersWithPurchases = customerGroups.Count,
            RepeatCustomerCount         = customerGroups.Count(c => c.IsRepeat),
            TopCustomers                = topCustomers,
            RepeatCustomers             = repeatCustomers,
        });
    }

    private class LinkedSaleRow
    {
        public Guid     CustomerId   { get; set; }
        public string   CustomerName { get; set; } = string.Empty;
        public string   MobileNumber { get; set; } = string.Empty;
        public DateOnly InvoiceDate  { get; set; }
        public decimal  GrandTotal   { get; set; }
    }
}