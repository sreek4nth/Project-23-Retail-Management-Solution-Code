using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Cancel;

public class PurchaseOrder_Cancel_Command : IRequest<Result<PurchaseOrder_Cancel_Response>>
{
    public Guid PurchaseOrderId { get; set; }
    public string? CancellationReason { get; set; }
}

public class PurchaseOrder_Cancel_Response
{
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public PurchaseOrderStatus Status { get; set; }
    public DateTime CancelledAt { get; set; }
}

public class PurchaseOrder_Cancel_Handler
    : IRequestHandler<PurchaseOrder_Cancel_Command, Result<PurchaseOrder_Cancel_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public PurchaseOrder_Cancel_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<PurchaseOrder_Cancel_Response>> Handle(
        PurchaseOrder_Cancel_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var po = await _db.PurchaseOrders
            .FirstOrDefaultAsync(p => p.Id == request.PurchaseOrderId && p.TenantId == tenantId, cancellationToken);

        if (po is null)
            return Result<PurchaseOrder_Cancel_Response>.Failure("Purchase order not found.");

        if (po.Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Submitted or PurchaseOrderStatus.Approved))
            return Result<PurchaseOrder_Cancel_Response>.Failure("Only draft, submitted, or approved purchase orders can be cancelled.");

        var hasReceipts = await _db.GoodsReceipts
            .AnyAsync(gr => gr.PurchaseOrderId == po.Id && gr.TenantId == tenantId, cancellationToken);

        if (hasReceipts)
            return Result<PurchaseOrder_Cancel_Response>.Failure("Cannot cancel a purchase order that already has goods receipts. Close it instead.");

        po.Status              = PurchaseOrderStatus.Cancelled;
        po.CancelledByUserId    = _user.UserId;
        po.CancelledAt          = DateTime.UtcNow;
        po.CancellationReason   = request.CancellationReason?.Trim();
        po.UpdatedAt            = DateTime.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            AuditAction.PurchaseOrderCancelled,
            nameof(PurchaseOrder),
            $"Purchase order {po.PoNumber} cancelled." + (string.IsNullOrWhiteSpace(request.CancellationReason) ? "" : $" Reason: {request.CancellationReason}"),
            po.Id,
            cancellationToken);

        return Result<PurchaseOrder_Cancel_Response>.Success(new PurchaseOrder_Cancel_Response
        {
            PurchaseOrderId = po.Id,
            PoNumber        = po.PoNumber,
            Status          = po.Status,
            CancelledAt     = po.CancelledAt!.Value,
        });
    }
}
