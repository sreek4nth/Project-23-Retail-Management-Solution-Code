using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Units;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Create;

public class PurchaseOrder_Create_Handler
    : IRequestHandler<PurchaseOrder_Create_Command, Result<PurchaseOrder_Create_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public PurchaseOrder_Create_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<PurchaseOrder_Create_Response>> Handle(
        PurchaseOrder_Create_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // Validate supplier belongs to this tenant and is active
        var supplierExists = await _db.Suppliers
            .AnyAsync(s => s.Id == request.SupplierId && s.TenantId == tenantId && s.IsActive, cancellationToken);

        if (!supplierExists)
            return Result<PurchaseOrder_Create_Response>.Failure("Supplier not found or is inactive for this tenant.");

        // Validate every product variant belongs to this tenant
        var variantIds = request.LineItems.Select(l => l.ProductVariantId).Distinct().ToList();
        var validVariantCount = await _db.ProductVariants
            .Include(v => v.Product)
            .CountAsync(v => variantIds.Contains(v.Id) && v.Product.TenantId == tenantId, cancellationToken);

        if (validVariantCount != variantIds.Count)
            return Result<PurchaseOrder_Create_Response>.Failure("One or more product variants were not found for this tenant.");

        // W1 slice 6c: quantities typed in another unit are converted exactly to the base unit first.
        var resolvedLines = new List<(PurchaseOrder_LineItem_Dto Line, LineUnitResult Unit)>();
        foreach (var (line, index) in request.LineItems.Select((l, i) => (l, i)))
        {
            var unit = await LineUnits.ResolveAsync(_db, tenantId, line.ProductVariantId,
                line.UnitId, line.EnteredQuantity, line.OrderedQuantity, cancellationToken);
            if (unit.Error is not null)
                return Result<PurchaseOrder_Create_Response>.Failure($"Line {index + 1}: {unit.Error}", "INVALID_UNIT_QUANTITY");
            resolvedLines.Add((line, unit));
        }

        // Generate next PoNumber for this tenant (PO-001, PO-002, …)
        var existingCount = await _db.PurchaseOrders.CountAsync(p => p.TenantId == tenantId, cancellationToken);
        var poNumber = $"PO-{(existingCount + 1):D3}";
        while (await _db.PurchaseOrders.AnyAsync(p => p.TenantId == tenantId && p.PoNumber == poNumber, cancellationToken))
        {
            existingCount++;
            poNumber = $"PO-{(existingCount + 1):D3}";
        }

        var purchaseOrder = new PurchaseOrder
        {
            TenantId             = tenantId,
            PoNumber             = poNumber,
            SupplierId           = request.SupplierId,
            Status               = PurchaseOrderStatus.Draft,
            OrderDate            = request.OrderDate,
            ExpectedDeliveryDate = request.ExpectedDeliveryDate,
            Remarks              = request.Remarks?.Trim(),
            CreatedByUserId      = _user.UserId,
            CreatedAt            = DateTime.UtcNow,
        };

        foreach (var (line, unit) in resolvedLines)
        {
            purchaseOrder.LineItems.Add(new PurchaseOrderLineItem
            {
                TenantId             = tenantId,
                PurchaseOrderId      = purchaseOrder.Id,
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

        purchaseOrder.TotalExpectedCost = purchaseOrder.LineItems.Sum(l => l.LineTotal);

        _db.PurchaseOrders.Add(purchaseOrder);

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            AuditAction.PurchaseOrderCreated,
            nameof(PurchaseOrder),
            $"Purchase order {purchaseOrder.PoNumber} created with {purchaseOrder.LineItems.Count} line item(s), total expected cost ₹{purchaseOrder.TotalExpectedCost}.",
            purchaseOrder.Id,
            cancellationToken);

        return Result<PurchaseOrder_Create_Response>.Success(new PurchaseOrder_Create_Response
        {
            PurchaseOrderId      = purchaseOrder.Id,
            PoNumber             = purchaseOrder.PoNumber,
            SupplierId           = purchaseOrder.SupplierId,
            Status               = purchaseOrder.Status,
            OrderDate            = purchaseOrder.OrderDate,
            ExpectedDeliveryDate = purchaseOrder.ExpectedDeliveryDate,
            TotalExpectedCost    = purchaseOrder.TotalExpectedCost,
            LineItemCount        = purchaseOrder.LineItems.Count,
            CreatedAt            = purchaseOrder.CreatedAt,
        });
    }
}
