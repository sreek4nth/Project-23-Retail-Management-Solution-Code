using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Customers.GetById;

// ── Query ────────────────────────────────────────────────────────────────────
public class Customer_GetById_Query : IRequest<Result<Customer_GetById_Response>>
{
    public Guid Id { get; set; }
}

// ── Response ─────────────────────────────────────────────────────────────────
public class Customer_GetById_Response
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Address { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

// ── Handler ──────────────────────────────────────────────────────────────────
public class Customer_GetById_Handler : IRequestHandler<Customer_GetById_Query, Result<Customer_GetById_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenantContext;

    public Customer_GetById_Handler(IAppDbContext db, ITenantContext tenantContext)
    {
        _db = db;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Customer_GetById_Response>> Handle(
        Customer_GetById_Query request,
        CancellationToken cancellationToken)
    {
        var customer = await _db.Customers
            .Where(c => c.Id == request.Id && c.TenantId == _tenantContext.TenantId)
            .Select(c => new Customer_GetById_Response
            {
                Id = c.Id,
                Name = c.Name,
                MobileNumber = c.MobileNumber,
                Email = c.Email,
                Address = c.Address,
                IsActive = c.IsActive,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (customer is null)
            return Result<Customer_GetById_Response>.Failure("Customer not found.");

        return Result<Customer_GetById_Response>.Success(customer);
    }
}
