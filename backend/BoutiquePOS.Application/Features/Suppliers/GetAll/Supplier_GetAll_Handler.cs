using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Suppliers.GetAll;

// ── Query ─────────────────────────────────────────────────────────────────────

public class Supplier_GetAll_Query : IRequest<Result<List<Supplier_GetAll_Response>>>
{
    /// <summary>Search by name (partial match).</summary>
    public string? Name { get; set; }

    /// <summary>Search by contact phone number (partial match).</summary>
    public string? Phone { get; set; }

    /// <summary>Search by supplier GSTIN (partial match).</summary>
    public string? Gstin { get; set; }

    /// <summary>Search by contact city (partial match).</summary>
    public string? City { get; set; }

    /// <summary>Search by contact person name (partial match).</summary>
    public string? ContactPerson { get; set; }

    /// <summary>Filter by active status. Null returns all.</summary>
    public bool? IsActive { get; set; }
}

// ── Response ──────────────────────────────────────────────────────────────────

public class Supplier_GetAll_Response
{
    public Guid SupplierId { get; set; }
    public string SupplierCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsPreferred { get; set; }
    public string SupplierType { get; set; } = string.Empty;
    public string? ContactPersonName { get; set; }
    public string? Phone { get; set; }
    public string? City { get; set; }
    public string? Gstin { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── Handler ───────────────────────────────────────────────────────────────────

public class Supplier_GetAll_Handler
    : IRequestHandler<Supplier_GetAll_Query, Result<List<Supplier_GetAll_Response>>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public Supplier_GetAll_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db     = db;
        _tenant = tenant;
    }

    public async Task<Result<List<Supplier_GetAll_Response>>> Handle(
        Supplier_GetAll_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var query = _db.Suppliers
            .Include(s => s.Contact)
            .Where(s => s.TenantId == tenantId)
            .AsQueryable();

        if (request.IsActive.HasValue)
            query = query.Where(s => s.IsActive == request.IsActive.Value);

        if (!string.IsNullOrWhiteSpace(request.Name))
            query = query.Where(s => s.Name.ToLower().Contains(request.Name.ToLower()));

        if (!string.IsNullOrWhiteSpace(request.Phone))
            query = query.Where(s => s.Contact != null && s.Contact.Phone != null &&
                                     s.Contact.Phone.Contains(request.Phone));

        if (!string.IsNullOrWhiteSpace(request.Gstin))
            query = query.Where(s => s.Contact != null && s.Contact.Gstin != null &&
                                     s.Contact.Gstin.ToLower().Contains(request.Gstin.ToLower()));

        if (!string.IsNullOrWhiteSpace(request.City))
            query = query.Where(s => s.Contact != null && s.Contact.City != null &&
                                     s.Contact.City.ToLower().Contains(request.City.ToLower()));

        if (!string.IsNullOrWhiteSpace(request.ContactPerson))
            query = query.Where(s => s.Contact != null && s.Contact.ContactPersonName != null &&
                                     s.Contact.ContactPersonName.ToLower().Contains(request.ContactPerson.ToLower()));

        var suppliers = await query
            .OrderByDescending(s => s.IsPreferred)
            .ThenBy(s => s.Name)
            .Select(s => new Supplier_GetAll_Response
            {
                SupplierId        = s.Id,
                SupplierCode      = s.SupplierCode,
                Name              = s.Name,
                IsActive          = s.IsActive,
                IsPreferred       = s.IsPreferred,
                SupplierType      = s.SupplierType.ToString(),
                ContactPersonName = s.Contact != null ? s.Contact.ContactPersonName : null,
                Phone             = s.Contact != null ? s.Contact.Phone : null,
                City              = s.Contact != null ? s.Contact.City : null,
                Gstin             = s.Contact != null ? s.Contact.Gstin : null,
                Remarks           = s.Remarks,
                CreatedAt         = s.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        return Result<List<Supplier_GetAll_Response>>.Success(suppliers);
    }
}