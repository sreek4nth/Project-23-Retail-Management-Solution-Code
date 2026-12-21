using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Inventory;
using BoutiquePOS.Application.Common.Purchasing;
using BoutiquePOS.Application.Features.Inventory.StockPlaces;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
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

    public const string OperationTypeName = "GoodsReceipt";   // W3 slice 1

    public async Task<Result<GoodsReceipt_Create_Response>> Handle(
        GoodsReceipt_Create_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        static Result<GoodsReceipt_Create_Response> Fail(string message, string code) =>
            Result<GoodsReceipt_Create_Response>.Failure(message, code);

        // W3 slice 1 (W3-01: receipt adds stock once): a key is required; a retry with the same key
        // and the same request replays the first result, a different request with it is refused.
        var key = request.OperationKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 64)
            return Fail("An Idempotency-Key header (up to 64 characters) is required.", GoodsReceiptErrors.Invalid);
        if (request.LineItems.Select(l => l.PurchaseOrderLineItemId).Distinct().Count() != request.LineItems.Count)
            return Fail("A purchase order line can be on the receipt only once.", GoodsReceiptErrors.Invalid);
        if (request.ReceivingKind.HasValue != request.ReceivingLocationId.HasValue)
            return Fail("Choose both the kind and the place receiving the goods.", GoodsReceiptErrors.Invalid);
        if (request.LineItems.Any(l => l.FreeQuantity < 0))
            return Fail("Free quantity cannot be below zero.", GoodsReceiptErrors.Invalid);

        // W3 slice 3 (DEC-04a): free units need the free-goods costing rule; until it is set they are refused.
        var freeGoodsRule = PurchaseCostingPolicy.NotSet;
        if (request.LineItems.Any(l => l.FreeQuantity > 0))
        {
            freeGoodsRule = (await PurchaseCostingPolicy.ReadAsync(_db, tenantId, cancellationToken)).FreeGoods;
            if (freeGoodsRule == PurchaseCostingPolicy.NotSet)
                return Fail("Free goods cannot be received until the costing rule for free goods (purchase.free_goods_cost, DEC-04a) is set.",
                    GoodsReceiptErrors.CostingRuleMissing);
        }

        // W3 slice 1 (GAP-W2-009): receiving place. In a group with shops the goods go to the chosen
        // shop or godown (default: the main place) and the user needs ManageStock in the shop that
        // owns it (owner: all shops). Groups without shops keep the C4 behaviour (no place, no check).
        var defaultPlace = await StockPlacementService.DefaultPlaceAsync(_db, tenantId, cancellationToken);
        StockPlace? place = null;
        if (defaultPlace is not null)
        {
            place = request.ReceivingKind is StockLocationKind kind && request.ReceivingLocationId is Guid placeId
                ? await StockPlacementService.FindPlaceAsync(_db, tenantId, kind, placeId, cancellationToken)
                : defaultPlace;
            if (place is null)
                return Fail("Shop or godown not found or not active.", GoodsReceiptErrors.PlaceNotFound);
            if (!await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, place.ShopId, ShopCapability.ManageStock, cancellationToken))
                return Fail("You do not have stock permission (ManageStock) for the shop receiving these goods.", GoodsReceiptErrors.Forbidden);
        }
        else if (request.ReceivingKind.HasValue)
            return Fail("Set up a shop before choosing a receiving place.", GoodsReceiptErrors.PlaceNotFound);

        var fingerprint = Fingerprint(request);
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;

        var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
            VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {key}, {OperationTypeName}, {fingerprint}, {string.Empty})
            ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", cancellationToken);
        if (claimed == 0)
        {
            var existing = await _db.PostedOperations.AsNoTracking()
                .Where(o => o.TenantId == tenantId && o.OperationKey == key)
                .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
                .FirstAsync(cancellationToken);
            if (existing.OperationType != OperationTypeName || existing.RequestFingerprint != fingerprint)
                return Fail("This Idempotency-Key was already used with a different request.", GoodsReceiptErrors.KeyConflict);
            var replay = JsonSerializer.Deserialize<GoodsReceipt_Create_Response>(existing.ResponseJson)
                ?? throw new InvalidOperationException("Stored goods receipt result could not be read.");
            replay.IsReplay = true;
            return Result<GoodsReceipt_Create_Response>.Success(replay);
        }

        // W3 slice 1: two receipts against the same purchase order wait for each other, so the
        // pending quantity is read after the lock and a line is never received beyond its order.
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            SELECT 1 FROM purchase_orders WHERE ""TenantId"" = {tenantId} AND ""Id"" = {request.PurchaseOrderId} FOR UPDATE", cancellationToken);

        var po = await _db.PurchaseOrders
            .Include(p => p.LineItems).ThenInclude(li => li.GoodsReceiptLineItems)
            .FirstOrDefaultAsync(p => p.Id == request.PurchaseOrderId && p.TenantId == tenantId, cancellationToken);

        if (po is null)
            return Fail("Purchase order not found.", GoodsReceiptErrors.NotFound);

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
            ReceivingLocationKind = place?.Kind,
            ReceivingLocationId   = place?.LocationId,
            ReceivingShopId       = place?.ShopId,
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
                FreeQuantity            = requestedLine.FreeQuantity,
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

            // W3 slice 3: paid + free units enter stock; the value added is the paid value only.
            // spread: one cost layer, paid value over all units; zero_cost: free units in their own zero-cost layer.
            var paid = (decimal)requestedLine.ReceivedQuantity;
            var free = (decimal)requestedLine.FreeQuantity;
            var units = paid + free;
            var valueIn = paid * requestedLine.ActualCostPrice;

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
                    QuantityOnHand   = units,
                    // C4 - costing: first receipt for this variant, weighted average = receipt cost
                    AverageCost      = units > 0 ? valueIn / units : requestedLine.ActualCostPrice,
                    TotalCostValue   = valueIn,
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
                var newTotalQty   = stock.QuantityOnHand + units;
                var newTotalValue = (stock.QuantityOnHand * oldAvg) + valueIn;

                stock.AverageCost    = newTotalQty > 0 ? newTotalValue / newTotalQty : 0m;
                stock.TotalCostValue = newTotalValue;
                stock.QuantityOnHand = newTotalQty;
                stock.LastUpdatedAt  = DateTime.UtcNow;
                stock.UpdatedAt      = DateTime.UtcNow;
            }

            // C4 - record one cost layer per receipt line (source of truth for historical valuation)
            var spread = free > 0 && freeGoodsRule == "spread";
            _db.StockCostLayers.Add(new StockCostLayer
            {
                TenantId          = tenantId,
                ProductVariantId  = poLine.ProductVariantId,
                RemainingQuantity = spread ? units : paid,
                UnitCost          = spread ? Math.Round(valueIn / units, 4, MidpointRounding.AwayFromZero) : requestedLine.ActualCostPrice,
                ReceivedAt        = DateTime.UtcNow,
                ReferenceType     = CostLayerReferenceType.GoodsReceipt,
                ReferenceId       = grLine.Id,
                IsEstimated       = false,
                CreatedAt         = DateTime.UtcNow,
            });
            if (free > 0 && !spread)
                _db.StockCostLayers.Add(new StockCostLayer
                {
                    TenantId          = tenantId,
                    ProductVariantId  = poLine.ProductVariantId,
                    RemainingQuantity = free,
                    UnitCost          = 0m,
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
                QuantityChange   = units,
                QuantityAfter    = quantityBefore + units,
                // C4 - cost fields for this movement (W3 slice 3: free units add quantity, not value)
                UnitCost         = units > 0 ? Math.Round(valueIn / units, 4, MidpointRounding.AwayFromZero) : requestedLine.ActualCostPrice,
                CostDelta        = valueIn,
                Reason           = free > 0
                    ? $"Goods receipt {receiptNumber} against {po.PoNumber} ({paid:0.###} paid + {free:0.###} free)"
                    : $"Goods receipt {receiptNumber} against {po.PoNumber}",
                OccurredAt       = DateTime.UtcNow,
                CreatedAt        = DateTime.UtcNow,
            });

            responseLines.Add(new GoodsReceipt_LineResult_Dto
            {
                PurchaseOrderLineItemId = poLine.Id,
                ProductVariantId        = poLine.ProductVariantId,
                ReceivedQuantity        = requestedLine.ReceivedQuantity,
                FreeQuantity            = requestedLine.FreeQuantity,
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

        string? receivingLabel = null;
        if (place is not null)
        {
            var places = await StockPlaceLookup.VisibleAsync(_db, tenantId, _user, cancellationToken);
            receivingLabel = StockPlaceLookup.LabelOf(places, place.Kind, place.LocationId);
        }

        var response = new GoodsReceipt_Create_Response
        {
            GoodsReceiptId                  = goodsReceipt.Id,
            ReceiptNumber                   = goodsReceipt.ReceiptNumber,
            PurchaseOrderId                 = po.Id,
            PoNumber                        = po.PoNumber,
            PurchaseOrderStatusAfterReceipt = po.Status,
            ReceivedDate                    = goodsReceipt.ReceivedDate,
            LineItems                       = responseLines,
            CreatedAt                       = goodsReceipt.CreatedAt,
            ReceivingKind                   = place?.Kind.ToString(),
            ReceivingLocationId             = place?.LocationId,
            ReceivingLabel                  = receivingLabel,
        };

        // W3 slice 1: keep the result for a replay, in the same transaction as the receipt.
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE posted_operations SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
            WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {key}", cancellationToken);
        if (tx is not null)
            await tx.CommitAsync(cancellationToken);

        return Result<GoodsReceipt_Create_Response>.Success(response);
    }

    private static string Fingerprint(GoodsReceipt_Create_Command r)
    {
        var sb = new StringBuilder();
        sb.Append(r.PurchaseOrderId.ToString("D")).Append('|')
          .Append(r.ReceivedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
          .Append(r.ReceivingKind?.ToString() ?? "-").Append(':').Append(r.ReceivingLocationId?.ToString("D") ?? "-").Append('|');
        foreach (var l in r.LineItems.OrderBy(l => l.PurchaseOrderLineItemId))
            sb.Append(l.PurchaseOrderLineItemId.ToString("D")).Append('=')
              .Append(l.ReceivedQuantity.ToString(CultureInfo.InvariantCulture)).Append('+')
              .Append(l.FreeQuantity.ToString(CultureInfo.InvariantCulture)).Append('@')
              .Append(l.ActualCostPrice.ToString("0.####", CultureInfo.InvariantCulture)).Append('#')
              .Append(JsonSerializer.Serialize(l.QualityRemarks?.Trim())).Append('|');
        sb.Append("remarks=").Append(JsonSerializer.Serialize(r.Remarks?.Trim()));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
