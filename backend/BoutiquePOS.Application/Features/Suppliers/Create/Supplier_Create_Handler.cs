using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Suppliers.Create;

public class Supplier_Create_Handler : IRequestHandler<Supplier_Create_Command, Result<Supplier_Create_Response>>
{
    private readonly IAppDbContext      _db;
    private readonly ITenantContext     _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService   _audit;

    public Supplier_Create_Handler(
        IAppDbContext db,
        ITenantContext tenant,
        ICurrentUserContext user,
        IAuditLogService audit)
    {
        _db     = db;
        _tenant = tenant;
        _user   = user;
        _audit  = audit;
    }

    public async Task<Result<Supplier_Create_Response>> Handle(
        Supplier_Create_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // Generate next SupplierCode for this tenant (SUP-001, SUP-002, …)
        var existingCount = await _db.Suppliers
            .CountAsync(s => s.TenantId == tenantId, cancellationToken);

        var supplierCode = $"SUP-{(existingCount + 1):D3}";

        // Ensure uniqueness in the unlikely event of a race condition
        while (await _db.Suppliers.AnyAsync(s => s.TenantId == tenantId && s.SupplierCode == supplierCode, cancellationToken))
        {
            existingCount++;
            supplierCode = $"SUP-{(existingCount + 1):D3}";
        }

        var supplier = new Supplier
        {
            TenantId        = tenantId,
            SupplierCode    = supplierCode,
            Name            = request.Name.Trim(),
            IsActive        = true,
            IsPreferred     = request.IsPreferred,
            SupplierType    = request.SupplierType,
            Remarks         = request.Remarks?.Trim(),
            CreatedByUserId = _user.UserId,
            CreatedAt       = DateTime.UtcNow,
        };

        var contact = new SupplierContact
        {
            SupplierId        = supplier.Id,
            ContactPersonName = request.ContactPersonName?.Trim(),
            Phone             = request.Phone?.Trim(),
            Email             = request.Email?.Trim(),
            Gstin             = request.Gstin?.Trim().ToUpperInvariant(),
            AddressLine1      = request.AddressLine1?.Trim(),
            City              = request.City?.Trim(),
            State             = request.State?.Trim(),
            Pincode           = request.Pincode?.Trim(),
            PaymentTerms      = request.PaymentTerms,
            CreatedAt         = DateTime.UtcNow,
        };

        supplier.Contact = contact;

        _db.Suppliers.Add(supplier);
        _db.SupplierContacts.Add(contact);

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
    AuditAction.SupplierUpdated,
    nameof(Supplier),
    $"Supplier '{supplier.Name}' ({supplier.SupplierCode}) updated.",
    supplier.Id,
    cancellationToken);
        return Result<Supplier_Create_Response>.Success(new Supplier_Create_Response
        {
            SupplierId   = supplier.Id,
            SupplierCode = supplier.SupplierCode,
            Name         = supplier.Name,
            IsActive     = supplier.IsActive,
            IsPreferred  = supplier.IsPreferred,
            SupplierType = supplier.SupplierType,
            Remarks      = supplier.Remarks,
            CreatedAt    = supplier.CreatedAt,
        });
    }
}