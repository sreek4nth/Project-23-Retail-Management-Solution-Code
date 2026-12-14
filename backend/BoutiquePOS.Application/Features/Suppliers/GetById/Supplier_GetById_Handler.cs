using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Suppliers.GetById;

// ── Query ─────────────────────────────────────────────────────────────────────

public class Supplier_GetById_Query : IRequest<Result<Supplier_GetById_Response>>
{
    public Guid SupplierId { get; set; }
}

// ── Response ──────────────────────────────────────────────────────────────────

public class Supplier_GetById_Response
{
    // Master
    public Guid SupplierId { get; set; }
    public string SupplierCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsPreferred { get; set; }
    public string SupplierType { get; set; } = string.Empty;
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    // Contact
    public string? ContactPersonName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Gstin { get; set; }
    public string? AddressLine1 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Pincode { get; set; }
    public string? PaymentTerms { get; set; }
}

// ── Handler ───────────────────────────────────────────────────────────────────

public class Supplier_GetById_Handler
    : IRequestHandler<Supplier_GetById_Query, Result<Supplier_GetById_Response>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public Supplier_GetById_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db     = db;
        _tenant = tenant;
    }

    public async Task<Result<Supplier_GetById_Response>> Handle(
        Supplier_GetById_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var supplier = await _db.Suppliers
            .Include(s => s.Contact)
            .FirstOrDefaultAsync(
                s => s.Id == request.SupplierId && s.TenantId == tenantId,
                cancellationToken);

        if (supplier is null)
            return Result<Supplier_GetById_Response>.Failure("Supplier not found.");

        var c = supplier.Contact;

        return Result<Supplier_GetById_Response>.Success(new Supplier_GetById_Response
        {
            SupplierId        = supplier.Id,
            SupplierCode      = supplier.SupplierCode,
            Name              = supplier.Name,
            IsActive          = supplier.IsActive,
            IsPreferred       = supplier.IsPreferred,
            SupplierType      = supplier.SupplierType.ToString(),
            Remarks           = supplier.Remarks,
            CreatedAt         = supplier.CreatedAt,
            UpdatedAt         = supplier.UpdatedAt,

            ContactPersonName = c?.ContactPersonName,
            Phone             = c?.Phone,
            Email             = c?.Email,
            Gstin             = c?.Gstin,
            AddressLine1      = c?.AddressLine1,
            City              = c?.City,
            State             = c?.State,
            Pincode           = c?.Pincode,
            PaymentTerms      = c?.PaymentTerms?.ToString(),
        });
    }
}