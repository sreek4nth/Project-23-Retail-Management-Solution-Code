using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Approve;

public class PurchaseOrder_Approve_Command : IRequest<Result<PurchaseOrder_Approve_Response>>
{
    public Guid PurchaseOrderId { get; set; }
}

public class PurchaseOrder_Approve_Response
{
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public PurchaseOrderStatus Status { get; set; }
    public DateTime ApprovedAt { get; set; }
}

public class PurchaseOrder_Approve_Handler
    : IRequestHandler<PurchaseOrder_Approve_Command, Result<PurchaseOrder_Approve_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public PurchaseOrder_Approve_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<PurchaseOrder_Approve_Response>> Handle(
        PurchaseOrder_Approve_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var po = await _db.PurchaseOrders
            .FirstOrDefaultAsync(p => p.Id == request.PurchaseOrderId && p.TenantId == tenantId, cancellationToken);

        if (po is null)
            return Result<PurchaseOrder_Approve_Response>.Failure("Purchase order not found.");

        if (po.Status != PurchaseOrderStatus.Submitted)
            return Result<PurchaseOrder_Approve_Response>.Failure("Only submitted purchase orders can be approved.");

        po.Status          = PurchaseOrderStatus.Approved;
        po.ApprovedByUserId = _user.UserId;
        po.ApprovedAt        = DateTime.UtcNow;
        po.UpdatedAt          = DateTime.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            AuditAction.PurchaseOrderApproved,
            nameof(PurchaseOrder),
            $"Purchase order {po.PoNumber} approved.",
            po.Id,
            cancellationToken);

        return Result<PurchaseOrder_Approve_Response>.Success(new PurchaseOrder_Approve_Response
        {
            PurchaseOrderId = po.Id,
            PoNumber        = po.PoNumber,
            Status          = po.Status,
            ApprovedAt      = po.ApprovedAt!.Value,
        });
    }
}
