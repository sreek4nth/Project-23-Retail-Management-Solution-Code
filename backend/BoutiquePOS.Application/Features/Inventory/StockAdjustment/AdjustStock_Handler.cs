using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Inventory.StockAdjustment;

public class AdjustStock_Handler : IRequestHandler<AdjustStock_Command, Result<AdjustStock_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;

    public AdjustStock_Handler(
        IAppDbContext context,
        ITenantContext tenantContext,
        ICurrentUserContext currentUserContext)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
    }

    public async Task<Result<AdjustStock_Response>> Handle(
        AdjustStock_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // Load variant (need CostPrice for positive-adjustment fallback)
        var variant = await _context.ProductVariants
            .FirstOrDefaultAsync(v => v.Id == request.ProductVariantId &&
                                       v.TenantId == tenantId &&
                                       v.IsActive,
                                 cancellationToken);

        if (variant is null)
            return Result<AdjustStock_Response>.Failure(
                "Product variant not found or is inactive.");

        var inventoryStock = await _context.InventoryStocks
            .FirstOrDefaultAsync(s => s.TenantId == tenantId &&
                                       s.ProductVariantId == request.ProductVariantId,
                                 cancellationToken);

        var currentQty = inventoryStock?.QuantityOnHand ?? 0;

        if (request.QuantityChange < 0)
        {
            var projectedQty = currentQty + request.QuantityChange;
            if (projectedQty < 0)
                return Result<AdjustStock_Response>.Failure(
                    $"Insufficient stock. Current quantity is {currentQty}. " +
                    $"Adjustment of {request.QuantityChange} would result in negative stock.");
        }

        var adjustedAt = DateTime.UtcNow;

        // 1. Create StockAdjustment record
        var adjustment = new Domain.Entities.Inventory.StockAdjustment
        {
            TenantId = tenantId,
            ProductVariantId = request.ProductVariantId,
            AdjustmentType = request.AdjustmentType,
            QuantityChange = request.QuantityChange,
            Reason = request.Reason.Trim(),
            AdjustedByUserId = _currentUserContext.UserId,
            AdjustedAt = adjustedAt
        };

        _context.StockAdjustments.Add(adjustment);

        // 2. Compute cost basis and update InventoryStock
        decimal quantityBefore;
        decimal? ledgerUnitCost;
        decimal? ledgerCostDelta;

        if (request.QuantityChange > 0)
        {
            var unitCost = request.UnitCost ?? variant.CostPrice;
            var isEstimated = !request.UnitCost.HasValue && variant.CostPrice == 0m;

            if (inventoryStock is null)
            {
                quantityBefore = 0m;
                inventoryStock = new Domain.Entities.Inventory.InventoryStock
                {
                    TenantId = tenantId,
                    ProductVariantId = request.ProductVariantId,
                    QuantityOnHand = request.QuantityChange,
                    AverageCost = unitCost,
                    TotalCostValue = request.QuantityChange * unitCost,
                    LastUpdatedAt = adjustedAt
                };
                _context.InventoryStocks.Add(inventoryStock);
            }
            else
            {
                quantityBefore = inventoryStock.QuantityOnHand;
                var oldAvg = inventoryStock.AverageCost ?? 0m;
                var newTotalQty = inventoryStock.QuantityOnHand + request.QuantityChange;
                var newTotalValue = (inventoryStock.QuantityOnHand * oldAvg)
                                  + (request.QuantityChange * unitCost);

                inventoryStock.AverageCost    = newTotalQty > 0 ? newTotalValue / newTotalQty : 0m;
                inventoryStock.TotalCostValue = newTotalValue;
                inventoryStock.QuantityOnHand = newTotalQty;
                inventoryStock.LastUpdatedAt  = adjustedAt;
                inventoryStock.UpdatedAt      = adjustedAt;
            }

            _context.StockCostLayers.Add(new StockCostLayer
            {
                TenantId          = tenantId,
                ProductVariantId  = request.ProductVariantId,
                RemainingQuantity = request.QuantityChange,
                UnitCost          = unitCost,
                ReceivedAt        = adjustedAt,
                ReferenceType     = CostLayerReferenceType.Adjustment,
                ReferenceId       = adjustment.Id,
                IsEstimated       = isEstimated,
                EstimatedReason   = isEstimated ? "Fallback from ProductVariant.CostPrice; no UnitCost supplied." : null,
                CreatedAt         = adjustedAt
            });

            ledgerUnitCost  = unitCost;
            ledgerCostDelta = request.QuantityChange * unitCost;
        }
        else
        {
            var currentAvg = inventoryStock?.AverageCost;

            if (inventoryStock is null)
            {
                quantityBefore = 0m;
                inventoryStock = new Domain.Entities.Inventory.InventoryStock
                {
                    TenantId = tenantId,
                    ProductVariantId = request.ProductVariantId,
                    QuantityOnHand = request.QuantityChange,
                    LastUpdatedAt = adjustedAt
                };
                _context.InventoryStocks.Add(inventoryStock);
            }
            else
            {
                quantityBefore = inventoryStock.QuantityOnHand;
                inventoryStock.QuantityOnHand += request.QuantityChange;
                if (inventoryStock.AverageCost.HasValue)
                {
                    inventoryStock.TotalCostValue = inventoryStock.AverageCost.Value * inventoryStock.QuantityOnHand;
                }
                inventoryStock.LastUpdatedAt = adjustedAt;
                inventoryStock.UpdatedAt = adjustedAt;
            }

            if (currentAvg.HasValue && currentAvg.Value > 0m)
            {
                ledgerUnitCost  = currentAvg.Value;
                ledgerCostDelta = request.QuantityChange * currentAvg.Value;
            }
            else
            {
                ledgerUnitCost  = null;
                ledgerCostDelta = null;
            }
        }

        // 3. Write immutable ledger row with cost fields
        var ledgerEntry = new InventoryLedger
        {
            TenantId = tenantId,
            ProductVariantId = request.ProductVariantId,
            MovementType = MovementType.Adjustment,
            ReferenceId = adjustment.Id,
            QuantityBefore = quantityBefore,
            QuantityChange = request.QuantityChange,
            QuantityAfter = inventoryStock.QuantityOnHand,
            UnitCost = ledgerUnitCost,
            CostDelta = ledgerCostDelta,
            Reason = $"{request.AdjustmentType}: {request.Reason.Trim()}",
            CreatedByUserId = _currentUserContext.UserId,
            OccurredAt = adjustedAt
        };

        _context.InventoryLedger.Add(ledgerEntry);

        // 4. Persist atomically
        await _context.SaveChangesAsync(cancellationToken);

        return Result<AdjustStock_Response>.Success(new AdjustStock_Response
        {
            AdjustmentId = adjustment.Id,
            ProductVariantId = adjustment.ProductVariantId,
            AdjustmentType = adjustment.AdjustmentType,
            QuantityChange = adjustment.QuantityChange,
            UpdatedQuantityOnHand = (int)inventoryStock.QuantityOnHand,
            Reason = adjustment.Reason,
            AdjustedAt = adjustment.AdjustedAt
        });
    }
}
