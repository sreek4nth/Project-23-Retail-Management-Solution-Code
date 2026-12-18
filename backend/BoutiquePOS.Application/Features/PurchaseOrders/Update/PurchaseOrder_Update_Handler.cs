using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.PurchaseOrders.Create;
using BoutiquePOS.Application.Features.Units;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Update;

public class PurchaseOrder_Update_Handler
    : IRequestHandler<PurchaseOrder_Update_Command, Result<PurchaseOrder_Update_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogService _audit;

    public PurchaseOrder_Update_Handler(IAppDbContext db, ITenantContext tenant, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _audit = audit;
    }

    public async Task<Result<PurchaseOrder_Update_Response>> Handle(
        PurchaseOrder_Update_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var po = await _db.PurchaseOrders
            .Include(p => p.LineItems)
            .FirstOrDefaultAsync(p => p.Id == request.PurchaseOrderId && p.TenantId == tenantId, cancellationToken);

        if (po is null)
            return Result<PurchaseOrder_Update_Response>.Failure("Purchase order not found.");

        if (po.Status != PurchaseOrderStatus.Draft)
            return Result<PurchaseOrder_Update_Response>.Failure("Only draft purchase orders can be edited.");

        var supplierExists = await _db.Suppliers
            .AnyAsync(s => s.Id == request.SupplierId && s.TenantId == tenantId && s.IsActive, cancellationToken);

        if (!supplierExists)
            return Result<PurchaseOrder_Update_Response>.Failure("Supplier not found or is inactive for this tenant.");

        var variantIds = request.LineItems.Select(l => l.ProductVariantId).Distinct().ToList();
        var validVariantCount = await _db.ProductVariants
            .Include(v => v.Product)
            .CountAsync(v => variantIds.Contains(v.Id) && v.Product.TenantId == tenantId, cancellationToken);

        if (validVariantCount != variantIds.Count)
            return Result<PurchaseOrder_Update_Response>.Failure("One or more product variants were not found for this tenant.");

        // W1 slice 6c: quantities typed in another unit are converted exactly to the base unit first.
        var resolvedLines = new List<(PurchaseOrder_LineItem_Dto Line, LineUnitResult Unit)>();
        foreach (var (line, index) in request.LineItems.Select((l, i) => (l, i)))
        {
            var unit = await LineUnits.ResolveAsync(_db, tenantId, line.ProductVariantId,
                line.UnitId, line.EnteredQuantity, line.OrderedQuantity, cancellationToken);
            if (unit.Error is not null)
                return Result<PurchaseOrder_Update_Response>.Failure($"Line {index + 1}: {unit.Error}", "INVALID_UNIT_QUANTITY");
            resolvedLines.Add((line, unit));
        }

        po.SupplierId           = request.SupplierId;
        po.OrderDate            = request.OrderDate;
        po.ExpectedDeliveryDate = request.ExpectedDeliveryDate;
        po.Remarks              = request.Remarks?.Trim();
        po.UpdatedAt            = DateTime.UtcNow;

        foreach (var existing in po.LineItems.ToList())
            _db.PurchaseOrderLineItems.Remove(existing);

        po.LineItems.Clear();

        foreach (var (line, unit) in resolvedLines)
        {
            po.LineItems.Add(new PurchaseOrderLineItem
            {
                TenantId             = tenantId,
                PurchaseOrderId      = po.Id,
                ProductVariantId     = line.ProductVariantId,
                OrderedQuantity      = unit.BaseQuantity,
                ExpectedCostPrice    = line.ExpectedCostPrice,
                ExpectedDeliveryDate = line.ExpectedDeliveryDate,
                LineTotal            = unit.BaseQuantity * line.ExpectedCostPrice,
                EnteredUnitCode      = unit.Snapshot?.Code,            // W1 slice 6c
                EnteredUnitFactor    = unit.Snapshot?.Factor,
                EnteredQuantity      = unit.Snapshot?.EnteredQuantity,
                CreatedAt            = DateTime.UtcNow,
            });
        }

        po.TotalExpectedCost = po.LineItems.Sum(l => l.LineTotal);

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            AuditAction.PurchaseOrderUpdated,
            nameof(PurchaseOrder),
            $"Purchase order {po.PoNumber} updated — {po.LineItems.Count} line item(s), total expected cost ₹{po.TotalExpectedCost}.",
            po.Id,
            cancellationToken);

        return Result<PurchaseOrder_Update_Response>.Success(new PurchaseOrder_Update_Response
        {
            PurchaseOrderId      = po.Id,
            PoNumber             = po.PoNumber,
            SupplierId           = po.SupplierId,
            Status               = po.Status,
            OrderDate            = po.OrderDate,
            ExpectedDeliveryDate = po.ExpectedDeliveryDate,
            TotalExpectedCost    = po.TotalExpectedCost,
            LineItemCount        = po.LineItems.Count,
            UpdatedAt            = po.UpdatedAt,
        });
    }
}
