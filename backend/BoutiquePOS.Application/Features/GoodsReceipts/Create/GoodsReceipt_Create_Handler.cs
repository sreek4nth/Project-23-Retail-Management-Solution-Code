using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.GoodsReceipts.Create;

public class GoodsReceipt_Create_Handler
    : IRequestHandler<GoodsReceipt_Create_Command, Result<GoodsReceipt_Create_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public GoodsReceipt_Create_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<GoodsReceipt_Create_Response>> Handle(
        GoodsReceipt_Create_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var po = await _db.PurchaseOrders
            .Include(p => p.LineItems).ThenInclude(li => li.GoodsReceiptLineItems)
            .FirstOrDefaultAsync(p => p.Id == request.PurchaseOrderId && p.TenantId == tenantId, cancellationToken);

        if (po is null)
            return Result<GoodsReceipt_Create_Response>.Failure("Purchase order not found.");

        if (po.Status != PurchaseOrderStatus.Approved)
            return Result<GoodsReceipt_Create_Response>.Failure("Goods can only be received against an approved purchase order.");

        // Validate every requested line belongs to this PO and does not exceed the pending quantity
        var lineItemsById = po.LineItems.ToDictionary(li => li.Id);

        foreach (var requestedLine in request.LineItems)
        {
            if (!lineItemsById.TryGetValue(requestedLine.PurchaseOrderLineItemId, out var poLine))
                return Result<GoodsReceipt_Create_Response>.Failure(
                    "One or more line items do not belong to this purchase order.");

            var alreadyReceived = poLine.GoodsReceiptLineItems.Sum(g => g.ReceivedQuantity);
            var pending = poLine.OrderedQuantity - alreadyReceived;

            if (requestedLine.ReceivedQuantity > pending)
                return Result<GoodsReceipt_Create_Response>.Failure(
                    $"Received quantity ({requestedLine.ReceivedQuantity}) exceeds pending quantity ({pending}) for this line item.");
        }

        // C4 final run (09 Dec 2026, Part A): snapshot what was received BEFORE this
        // receipt. Adding the new GoodsReceiptLineItem below lets EF fix it up into
        // poLine.GoodsReceiptLineItems, so summing that navigation afterwards and
        // also adding request.LineItems counted this receipt twice and closed a
        // partially received PO (5 of 10 received -> "fully received").
        var receivedBeforeThisReceipt = po.LineItems.ToDictionary(
            li => li.Id,
            li => li.GoodsReceiptLineItems.Sum(g => g.ReceivedQuantity));

        // Generate next ReceiptNumber for this tenant (GRN-001, GRN-002, ...)
        var existingCount = await _db.GoodsReceipts.CountAsync(g => g.TenantId == tenantId, cancellationToken);
        var receiptNumber = $"GRN-{(existingCount + 1):D3}";
        while (await _db.GoodsReceipts.AnyAsync(g => g.TenantId == tenantId && g.ReceiptNumber == receiptNumber, cancellationToken))
        {
            existingCount++;
            receiptNumber = $"GRN-{(existingCount + 1):D3}";
        }

        var goodsReceipt = new GoodsReceipt
        {
            TenantId         = tenantId,
            PurchaseOrderId  = po.Id,
            ReceiptNumber    = receiptNumber,
            ReceivedDate     = request.ReceivedDate,
            ReceivedByUserId = _user.UserId,
            Remarks          = request.Remarks?.Trim(),
            CreatedAt        = DateTime.UtcNow,
        };

        var responseLines = new List<GoodsReceipt_LineResult_Dto>();

        foreach (var requestedLine in request.LineItems)
        {
            var poLine = lineItemsById[requestedLine.PurchaseOrderLineItemId];

            var grLine = new GoodsReceiptLineItem
            {
                TenantId                = tenantId,
                GoodsReceiptId          = goodsReceipt.Id,
                PurchaseOrderLineItemId = poLine.Id,
                ReceivedQuantity        = requestedLine.ReceivedQuantity,
                ActualCostPrice         = requestedLine.ActualCostPrice,
                QualityRemarks          = requestedLine.QualityRemarks?.Trim(),
                CreatedAt               = DateTime.UtcNow,
            };
            // W2 slice 4b (GAP-W1-026): keep the receipt in the unit the line was ordered in.
            var receivedUnit = BoutiquePOS.Application.Features.Units.LineUnits.FromOriginal(
                poLine.EnteredUnitCode, poLine.EnteredUnitFactor, requestedLine.ReceivedQuantity);
            grLine.EnteredUnitCode   = receivedUnit?.Code;
            grLine.EnteredUnitFactor = receivedUnit?.Factor;
            grLine.EnteredQuantity   = receivedUnit?.EnteredQuantity;
            goodsReceipt.LineItems.Add(grLine);
            _db.GoodsReceiptLineItems.Add(grLine);

            // Post to inventory (same mechanism StockEntry uses)
            var stock = await _db.InventoryStocks
                .FirstOrDefaultAsync(
                    s => s.ProductVariantId == poLine.ProductVariantId && s.TenantId == tenantId,
                    cancellationToken);

            decimal quantityBefore;
            if (stock is null)
            {
                quantityBefore = 0;
                stock = new InventoryStock
                {
                    TenantId         = tenantId,
                    ProductVariantId = poLine.ProductVariantId,
                    QuantityOnHand   = requestedLine.ReceivedQuantity,
                    // C4 - costing: first receipt for this variant, weighted average = receipt cost
                    AverageCost      = requestedLine.ActualCostPrice,
                    TotalCostValue   = requestedLine.ReceivedQuantity * requestedLine.ActualCostPrice,
                    LastUpdatedAt    = DateTime.UtcNow,
                    CreatedAt        = DateTime.UtcNow,
                };
                _db.InventoryStocks.Add(stock);
            }
            else
            {
                quantityBefore = stock.QuantityOnHand;

                // C4 - moving weighted average: newAvg = (oldQty*oldAvg + newQty*newCost)/(oldQty+newQty)
                // existing AverageCost is NULL on rows backfilled before cost tracking - treat as 0
                var oldAvg = stock.AverageCost ?? 0m;
                var newTotalQty   = stock.QuantityOnHand + requestedLine.ReceivedQuantity;
                var newTotalValue = (stock.QuantityOnHand * oldAvg)
                                  + (requestedLine.ReceivedQuantity * requestedLine.ActualCostPrice);

                stock.AverageCost    = newTotalQty > 0 ? newTotalValue / newTotalQty : 0m;
                stock.TotalCostValue = newTotalValue;
                stock.QuantityOnHand = newTotalQty;
                stock.LastUpdatedAt  = DateTime.UtcNow;
                stock.UpdatedAt      = DateTime.UtcNow;
            }

            // C4 - record one cost layer per receipt line (source of truth for historical valuation)
            _db.StockCostLayers.Add(new StockCostLayer
            {
                TenantId          = tenantId,
                ProductVariantId  = poLine.ProductVariantId,
                RemainingQuantity = requestedLine.ReceivedQuantity,
                UnitCost          = requestedLine.ActualCostPrice,
                ReceivedAt        = DateTime.UtcNow,
                ReferenceType     = CostLayerReferenceType.GoodsReceipt,
                ReferenceId       = grLine.Id,
                IsEstimated       = false,
                CreatedAt         = DateTime.UtcNow,
            });

            _db.InventoryLedger.Add(new InventoryLedger
            {
                TenantId         = tenantId,
                ProductVariantId = poLine.ProductVariantId,
                MovementType     = MovementType.GoodsReceipt,
                ReferenceId      = grLine.Id,
                QuantityBefore   = quantityBefore,
                QuantityChange   = requestedLine.ReceivedQuantity,
                QuantityAfter    = quantityBefore + requestedLine.ReceivedQuantity,
                // C4 - cost fields for this movement
                UnitCost         = requestedLine.ActualCostPrice,
                CostDelta        = requestedLine.ReceivedQuantity * requestedLine.ActualCostPrice,
                Reason           = $"Goods receipt {receiptNumber} against {po.PoNumber}",
                OccurredAt       = DateTime.UtcNow,
                CreatedAt        = DateTime.UtcNow,
            });

            responseLines.Add(new GoodsReceipt_LineResult_Dto
            {
                PurchaseOrderLineItemId = poLine.Id,
                ProductVariantId        = poLine.ProductVariantId,
                ReceivedQuantity        = requestedLine.ReceivedQuantity,
                ActualCostPrice         = requestedLine.ActualCostPrice,
                UpdatedQuantityOnHand   = (int)stock.QuantityOnHand,
            });
        }

        _db.GoodsReceipts.Add(goodsReceipt);

        // Auto-close the PO once every line is fully received
        var isFullyReceived = po.LineItems.All(li =>
        {
            var totalReceived = receivedBeforeThisReceipt[li.Id]
                + request.LineItems.Where(r => r.PurchaseOrderLineItemId == li.Id).Sum(r => r.ReceivedQuantity);
            return totalReceived >= li.OrderedQuantity;
        });

        if (isFullyReceived)
        {
            po.Status    = PurchaseOrderStatus.Closed;
            po.ClosedAt  = DateTime.UtcNow;
            po.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            AuditAction.GoodsReceiptPosted,
            nameof(GoodsReceipt),
            $"Goods receipt {receiptNumber} posted against {po.PoNumber} - {responseLines.Count} line item(s).",
            goodsReceipt.Id,
            cancellationToken);

        await _audit.LogAsync(
            AuditAction.GoodsReceiptPosted,
            nameof(PurchaseOrder),
            $"Goods receipt {receiptNumber} posted - {responseLines.Sum(l => l.ReceivedQuantity)} unit(s) received.",
            po.Id,
            cancellationToken);

        if (isFullyReceived)
        {
            await _audit.LogAsync(
                AuditAction.PurchaseOrderClosed,
                nameof(PurchaseOrder),
                $"Purchase order {po.PoNumber} closed - fully received.",
                po.Id,
                cancellationToken);
        }

        return Result<GoodsReceipt_Create_Response>.Success(new GoodsReceipt_Create_Response
        {
            GoodsReceiptId                  = goodsReceipt.Id,
            ReceiptNumber                   = goodsReceipt.ReceiptNumber,
            PurchaseOrderId                 = po.Id,
            PoNumber                        = po.PoNumber,
            PurchaseOrderStatusAfterReceipt = po.Status,
            ReceivedDate                    = goodsReceipt.ReceivedDate,
            LineItems                       = responseLines,
            CreatedAt                       = goodsReceipt.CreatedAt,
        });
    }
}
