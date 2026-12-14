using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Suppliers.Deactivate;

public class Supplier_Deactivate_Command : IRequest<Result<bool>>
{
    public Guid SupplierId { get; set; }
}

public class Supplier_Deactivate_Handler : IRequestHandler<Supplier_Deactivate_Command, Result<bool>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService    _audit;

    public Supplier_Deactivate_Handler(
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

    public async Task<Result<bool>> Handle(
        Supplier_Deactivate_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var supplier = await _db.Suppliers
            .FirstOrDefaultAsync(
                s => s.Id == request.SupplierId && s.TenantId == tenantId,
                cancellationToken);

        if (supplier is null)
            return Result<bool>.Failure("Supplier not found.");

        if (!supplier.IsActive)
            return Result<bool>.Failure("Supplier is already inactive.");

        supplier.IsActive        = false;
        supplier.UpdatedByUserId = _user.UserId;
        supplier.UpdatedAt       = DateTime.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
    AuditAction.SupplierUpdated,
    nameof(Supplier),
    $"Supplier '{supplier.Name}' ({supplier.SupplierCode}) updated.",
    supplier.Id,
    cancellationToken);
        return Result<bool>.Success(true);
    }
}