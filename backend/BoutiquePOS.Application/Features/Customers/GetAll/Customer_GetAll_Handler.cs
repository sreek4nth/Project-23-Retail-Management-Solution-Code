using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Customers.GetAll;

// ── Query ────────────────────────────────────────────────────────────────────
public class Customer_GetAll_Query : IRequest<Result<List<Customer_GetAll_Response>>>
{
    /// <summary>Optional search term matched against Name or MobileNumber.</summary>
    public string? SearchTerm { get; set; }
    public bool? IsActive { get; set; } = true;
}

// ── Response ─────────────────────────────────────────────────────────────────
public class Customer_GetAll_Response
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Address { get; set; }
    public bool IsActive { get; set; }
    public int TotalPurchases { get; set; }
    public decimal TotalSpend { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── Handler ──────────────────────────────────────────────────────────────────
public class Customer_GetAll_Handler : IRequestHandler<Customer_GetAll_Query, Result<List<Customer_GetAll_Response>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenantContext;

    public Customer_GetAll_Handler(IAppDbContext db, ITenantContext tenantContext)
    {
        _db = db;
        _tenantContext = tenantContext;
    }

    public async Task<Result<List<Customer_GetAll_Response>>> Handle(
        Customer_GetAll_Query request,
        CancellationToken cancellationToken)
    {
        var query = _db.Customers
            .Where(c => c.TenantId == _tenantContext.TenantId);

        if (request.IsActive.HasValue)
            query = query.Where(c => c.IsActive == request.IsActive.Value);

        if (!string.IsNullOrWhiteSpace(request.SearchTerm))
        {
            var term = request.SearchTerm.Trim().ToLower();
            query = query.Where(c =>
                c.Name.ToLower().Contains(term) ||
                c.MobileNumber.Contains(term));
        }

        var customers = await query
            .OrderBy(c => c.Name)
            .Select(c => new Customer_GetAll_Response
            {
                Id = c.Id,
                Name = c.Name,
                MobileNumber = c.MobileNumber,
                Email = c.Email,
                Address = c.Address,
                IsActive = c.IsActive,
                TotalPurchases = c.Sales.Count(s => s.TenantId == _tenantContext.TenantId && s.VoidedAt == null),
                TotalSpend = c.Sales
                              .Where(s => s.TenantId == _tenantContext.TenantId && s.VoidedAt == null)
                              .Sum(s => (decimal?)s.GrandTotal) ?? 0m,
                CreatedAt = c.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        return Result<List<Customer_GetAll_Response>>.Success(customers);
    }
}
