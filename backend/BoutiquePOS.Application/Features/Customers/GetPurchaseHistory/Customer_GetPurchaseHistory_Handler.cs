using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Customers.GetPurchaseHistory;

// -- Query ------------------------------------------------------------------
public class Customer_GetPurchaseHistory_Query : IRequest<Result<List<Customer_PurchaseHistory_Item>>>
{
    public Guid CustomerId { get; set; }
}

// -- Response ---------------------------------------------------------------
public class Customer_PurchaseHistory_Item
{
    public Guid SaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string InvoiceDate { get; set; } = string.Empty;
    public decimal GrandTotal { get; set; }
    public decimal ItemCount { get; set; }
    public string PaymentSummary { get; set; } = string.Empty;
}

// -- Handler ----------------------------------------------------------------
public class Customer_GetPurchaseHistory_Handler
    : IRequestHandler<Customer_GetPurchaseHistory_Query, Result<List<Customer_PurchaseHistory_Item>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _user;

    public Customer_GetPurchaseHistory_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext user)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<List<Customer_PurchaseHistory_Item>>> Handle(
        Customer_GetPurchaseHistory_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // Verify customer belongs to this tenant
        var customerExists = await _context.Customers
            .AnyAsync(c => c.Id == request.CustomerId && c.TenantId == tenantId, cancellationToken);

        if (!customerExists)
            return Result<List<Customer_PurchaseHistory_Item>>.Failure("Customer not found.");

        // W5.1-0a (GAP-W5-001): only the bills of shops this user may see.
        var scope = await LegacyReportScope.ForAsync(_context, tenantId, _user, cancellationToken);
        var all = scope.Everything;
        var ids = scope.ShopIds.ToList();
        var unassigned = scope.IncludeUnassigned;

        // Load sales with invoice and payment splits for this customer
        var sales = await _context.Sales
            .Where(s => s.CustomerId == request.CustomerId && s.TenantId == tenantId
                     && s.VoidedAt == null) // C4 P0-5: voided sales are not purchases
            .Where(s => all || (s.ShopId != null && ids.Contains(s.ShopId.Value)) || (unassigned && s.ShopId == null))
            .Include(s => s.Invoice)
            .Include(s => s.Items)
            .Include(s => s.Payment)
                .ThenInclude(p => p!.Splits)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync(cancellationToken);

        var result = sales
            .Where(s => s.Invoice != null)
            .Select(s =>
            {
                // Build payment summary from PaymentSplits
                var splits = s.Payment?.Splits ?? new List<Domain.Entities.Billing.PaymentSplit>();
                var paymentSummary = splits.Count == 1
                    ? splits.First().PaymentMode.ToString()
                    : splits.Count > 1
                        ? "Split (" + string.Join(" + ", splits.Select(p => p.PaymentMode.ToString())) + ")"
                        : "-";

                return new Customer_PurchaseHistory_Item
                {
                    SaleId = s.Id,
                    InvoiceNumber = s.Invoice!.InvoiceNumber,
                    InvoiceDate = s.Invoice.InvoiceDate.ToString("yyyy-MM-dd"),
                    GrandTotal = s.GrandTotal,
                    ItemCount = s.Items.Sum(i => i.Quantity),
                    PaymentSummary = paymentSummary,
                };
            })
            .ToList();

        return Result<List<Customer_PurchaseHistory_Item>>.Success(result);
    }
}