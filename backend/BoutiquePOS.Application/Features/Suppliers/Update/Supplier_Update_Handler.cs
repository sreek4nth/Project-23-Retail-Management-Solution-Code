using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Suppliers.Update;

public class Supplier_Update_Handler : IRequestHandler<Supplier_Update_Command, Result<Supplier_Update_Response>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService    _audit;

    public Supplier_Update_Handler(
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

    public async Task<Result<Supplier_Update_Response>> Handle(
        Supplier_Update_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var supplier = await _db.Suppliers
            .Include(s => s.Contact)
            .FirstOrDefaultAsync(
                s => s.Id == request.SupplierId && s.TenantId == tenantId,
                cancellationToken);

        if (supplier is null)
            return Result<Supplier_Update_Response>.Failure("Supplier not found.");

        // Update master fields
        supplier.Name            = request.Name.Trim();
        supplier.IsPreferred     = request.IsPreferred;
        supplier.SupplierType    = request.SupplierType;
        supplier.Remarks         = request.Remarks?.Trim();
        supplier.UpdatedByUserId = _user.UserId;
        supplier.UpdatedAt       = DateTime.UtcNow;

        // Update contact fields
        var contact = supplier.Contact;
        contact.ContactPersonName = request.ContactPersonName?.Trim();
        contact.Phone             = request.Phone?.Trim();
        contact.Email             = request.Email?.Trim();
        contact.Gstin             = request.Gstin?.Trim().ToUpperInvariant();
        contact.AddressLine1      = request.AddressLine1?.Trim();
        contact.City              = request.City?.Trim();
        contact.State             = request.State?.Trim();
        contact.Pincode           = request.Pincode?.Trim();
        contact.PaymentTerms      = request.PaymentTerms;
        contact.UpdatedAt         = DateTime.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
    AuditAction.SupplierUpdated,
    nameof(Supplier),
    $"Supplier '{supplier.Name}' ({supplier.SupplierCode}) updated.",
    supplier.Id,
    cancellationToken);
    
        return Result<Supplier_Update_Response>.Success(new Supplier_Update_Response
        {
            SupplierId   = supplier.Id,
            SupplierCode = supplier.SupplierCode,
            Name         = supplier.Name,
            IsActive     = supplier.IsActive,
            IsPreferred  = supplier.IsPreferred,
            SupplierType = supplier.SupplierType,
            Remarks      = supplier.Remarks,
            UpdatedAt    = supplier.UpdatedAt!.Value,
        });
    }
}