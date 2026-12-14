using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Submit;

public class PurchaseOrder_Submit_Command : IRequest<Result<PurchaseOrder_Submit_Response>>
{
    public Guid PurchaseOrderId { get; set; }
}

public class PurchaseOrder_Submit_Response
{
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public PurchaseOrderStatus Status { get; set; }
    public DateTime SubmittedAt { get; set; }
}

public class PurchaseOrder_Submit_Handler
    : IRequestHandler<PurchaseOrder_Submit_Command, Result<PurchaseOrder_Submit_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public PurchaseOrder_Submit_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<PurchaseOrder_Submit_Response>> Handle(
        PurchaseOrder_Submit_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var po = await _db.PurchaseOrders
            .Include(p => p.LineItems)
            .FirstOrDefaultAsync(p => p.Id == request.PurchaseOrderId && p.TenantId == tenantId, cancellationToken);

        if (po is null)
            return Result<PurchaseOrder_Submit_Response>.Failure("Purchase order not found.");

        if (po.Status != PurchaseOrderStatus.Draft)
            return Result<PurchaseOrder_Submit_Response>.Failure("Only draft purchase orders can be submitted.");

        if (po.LineItems.Count == 0)
            return Result<PurchaseOrder_Submit_Response>.Failure("Cannot submit a purchase order with no line items.");

        po.Status            = PurchaseOrderStatus.Submitted;
        po.SubmittedByUserId  = _user.UserId;
        po.SubmittedAt        = DateTime.UtcNow;
        po.UpdatedAt          = DateTime.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            AuditAction.PurchaseOrderSubmitted,
            nameof(PurchaseOrder),
            $"Purchase order {po.PoNumber} submitted for approval.",
            po.Id,
            cancellationToken);

        return Result<PurchaseOrder_Submit_Response>.Success(new PurchaseOrder_Submit_Response
        {
            PurchaseOrderId = po.Id,
            PoNumber        = po.PoNumber,
            Status          = po.Status,
            SubmittedAt     = po.SubmittedAt!.Value,
        });
    }
}
