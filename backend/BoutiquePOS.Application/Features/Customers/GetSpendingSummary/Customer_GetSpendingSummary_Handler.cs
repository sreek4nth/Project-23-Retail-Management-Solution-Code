using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Customers.GetSpendingSummary;

// ── Query ────────────────────────────────────────────────────────────────────
public class Customer_GetSpendingSummary_Query : IRequest<Result<Customer_GetSpendingSummary_Response>>
{
    public Guid CustomerId { get; set; }
}

// ── Response ─────────────────────────────────────────────────────────────────
public class Customer_GetSpendingSummary_Response
{
    public Guid CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public int InvoiceCount { get; set; }
    public decimal TotalSpend { get; set; }
    public decimal AverageInvoiceValue { get; set; }
    public DateTime? LastPurchaseDate { get; set; }
}

// ── Handler ──────────────────────────────────────────────────────────────────
public class Customer_GetSpendingSummary_Handler
    : IRequestHandler<Customer_GetSpendingSummary_Query, Result<Customer_GetSpendingSummary_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _user;

    public Customer_GetSpendingSummary_Handler(IAppDbContext db, ITenantContext tenantContext, ICurrentUserContext user)
    {
        _db = db;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<Customer_GetSpendingSummary_Response>> Handle(
        Customer_GetSpendingSummary_Query request,
        CancellationToken cancellationToken)
    {
        var customer = await _db.Customers
            .Where(c => c.Id == request.CustomerId
                     && c.TenantId == _tenantContext.TenantId)
            .Select(c => new { c.Id, c.Name })
            .FirstOrDefaultAsync(cancellationToken);

        if (customer is null)
            return Result<Customer_GetSpendingSummary_Response>.Failure("Customer not found.");

        // W5.1-0a (GAP-W5-001): only the bills of shops this user may see.
        var scope = await LegacyReportScope.ForAsync(_db, _tenantContext.TenantId, _user, cancellationToken);
        var all = scope.Everything;
        var ids = scope.ShopIds.ToList();
        var unassigned = scope.IncludeUnassigned;

        // All values calculated exclusively from real Phase 3 invoice/sale data
        var sales = await _db.Sales
            .Where(s => s.CustomerId == request.CustomerId
                     && s.TenantId == _tenantContext.TenantId
                     && s.VoidedAt == null) // C4 P0-5
            .Where(s => all || (s.ShopId != null && ids.Contains(s.ShopId.Value)) || (unassigned && s.ShopId == null))
            .Select(s => new { s.GrandTotal, s.CreatedAt })
            .ToListAsync(cancellationToken);

        var invoiceCount = sales.Count;
        var totalSpend = sales.Sum(s => s.GrandTotal);
        var avgInvoice = invoiceCount > 0 ? Math.Round(totalSpend / invoiceCount, 2) : 0m;
        var lastPurchase = sales.Count > 0
            ? sales.Max(s => s.CreatedAt)
            : (DateTime?)null;

        return Result<Customer_GetSpendingSummary_Response>.Success(
            new Customer_GetSpendingSummary_Response
            {
                CustomerId = customer.Id,
                CustomerName = customer.Name,
                InvoiceCount = invoiceCount,
                TotalSpend = totalSpend,
                AverageInvoiceValue = avgInvoice,
                LastPurchaseDate = lastPurchase,
            });
    }
}
