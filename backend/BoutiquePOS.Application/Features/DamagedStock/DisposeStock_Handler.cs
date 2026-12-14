using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.DamagedStock;

public class DisposeStock_Handler
    : IRequestHandler<DisposeStock_Command, Result<DisposeStock_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public DisposeStock_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<DisposeStock_Response>> Handle(
        DisposeStock_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        if (request.Quantity <= 0m)
            return Result<DisposeStock_Response>.Failure("Quantity must be greater than zero.");
        if (request.From == request.To)
            return Result<DisposeStock_Response>.Failure("From and To dispositions must differ.");
        if (request.From == StockDisposition.WrittenOff)
            return Result<DisposeStock_Response>.Failure("WrittenOff is terminal; no further disposition is allowed.");
        if (request.To == StockDisposition.Quarantined && request.From != StockDisposition.Sellable)
            return Result<DisposeStock_Response>.Failure("Only Sellable stock can move into Quarantined.");
        if (request.From == StockDisposition.Quarantined && request.To == StockDisposition.Damaged)
            return Result<DisposeStock_Response>.Failure("Quarantined cannot move to Damaged; use WriteOff or Reinstatement.");

        var requiresApproval =
            (request.From == StockDisposition.Sellable && request.To == StockDisposition.Quarantined)
            || request.To == StockDisposition.WrittenOff
            || (request.To == StockDisposition.Sellable && request.From != StockDisposition.Sellable);

        var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            // Load stock under FOR UPDATE to serialize concurrent dispositions.
            var stock = await _db.InventoryStocks
                .FromSqlRaw("SELECT * FROM inventory_stocks WHERE \"TenantId\" = {0} AND \"ProductVariantId\" = {1} FOR UPDATE",
                    tenantId, request.ProductVariantId)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(cancellationToken);

            if (stock is null)
                return Result<DisposeStock_Response>.Failure("Stock record not found for this variant.");

            // Confirm source bucket has enough quantity.
            decimal fromQty = request.From switch
            {
                StockDisposition.Sellable => stock.QuantityOnHand,
                StockDisposition.Damaged => stock.DamagedQuantity,
                StockDisposition.Quarantined => stock.QuarantinedQuantity,
                StockDisposition.WrittenOff => stock.WrittenOffQuantity,
                _ => 0m
            };
            if (fromQty < request.Quantity)
                return Result<DisposeStock_Response>.Failure(
                    $"Insufficient {request.From} quantity: available {fromQty}, requested {request.Quantity}.");

            // Consume approval token if required.
            if (requiresApproval)
            {
                if (!request.ApprovalTokenId.HasValue)
                    return Result<DisposeStock_Response>.Failure(
                        $"Disposition {request.From} -> {request.To} requires manager approval.");

                var expectedPurpose = request.To == StockDisposition.Sellable
                    ? ApprovalPurpose.DamagedStockReinstatement
                    : ApprovalPurpose.DamagedStockWriteOff;

                var token = await _db.ApprovalTokens
                    .FromSqlRaw("SELECT * FROM approval_tokens WHERE \"Id\" = {0} FOR UPDATE", request.ApprovalTokenId.Value)
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(cancellationToken);

                if (token is null)
                    return Result<DisposeStock_Response>.Failure("Approval token not found.");
                if (token.ConsumedAt.HasValue)
                    return Result<DisposeStock_Response>.Failure("Approval token has already been used.");
                if (token.ExpiresAt < DateTime.UtcNow)
                    return Result<DisposeStock_Response>.Failure("Approval token has expired.");
                if (token.Purpose != expectedPurpose)
                    return Result<DisposeStock_Response>.Failure(
                        $"Approval token has wrong purpose ({token.Purpose}); expected {expectedPurpose}.");

                var expectedHash = ApprovalPayloadHasher.ComputeDamagedStockHash(
                    request.ProductVariantId, request.Quantity,
                    request.From.ToString(), request.To.ToString(), request.Reason ?? string.Empty);
                if (!string.Equals(expectedHash, token.ApprovedPayloadHash, StringComparison.OrdinalIgnoreCase))
                    return Result<DisposeStock_Response>.Failure(
                        "Approval token does not match this variant, quantity, direction and reason. Request a new approval.");

                token.ConsumedAt = DateTime.UtcNow;
                token.ReferenceEntityType = "InventoryStock";
                token.ReferenceEntityId = stock.Id;
            }

            // Move quantity between buckets.
            var unitCost = stock.AverageCost ?? 0m;
            var costDelta = Math.Round(request.Quantity * unitCost, 2, MidpointRounding.AwayFromZero);

            // Decrement source bucket.
            switch (request.From)
            {
                case StockDisposition.Sellable:
                    stock.QuantityOnHand -= request.Quantity;
                    if (stock.TotalCostValue.HasValue)
                    {
                        stock.TotalCostValue -= costDelta;
                        if (stock.TotalCostValue.Value < 0m) stock.TotalCostValue = 0m;
                    }
                    break;
                case StockDisposition.Damaged:
                    stock.DamagedQuantity -= request.Quantity;
                    if (stock.DamagedCostValue.HasValue)
                    {
                        stock.DamagedCostValue -= costDelta;
                        if (stock.DamagedCostValue.Value < 0m) stock.DamagedCostValue = 0m;
                    }
                    break;
                case StockDisposition.Quarantined:
                    stock.QuarantinedQuantity -= request.Quantity;
                    if (stock.QuarantinedCostValue.HasValue)
                    {
                        stock.QuarantinedCostValue -= costDelta;
                        if (stock.QuarantinedCostValue.Value < 0m) stock.QuarantinedCostValue = 0m;
                    }
                    break;
            }

            // Increment destination bucket.
            switch (request.To)
            {
                case StockDisposition.Sellable:
                    stock.QuantityOnHand += request.Quantity;
                    stock.TotalCostValue = (stock.TotalCostValue ?? 0m) + costDelta;
                    break;
                case StockDisposition.Damaged:
                    stock.DamagedQuantity += request.Quantity;
                    stock.DamagedCostValue = (stock.DamagedCostValue ?? 0m) + costDelta;
                    break;
                case StockDisposition.Quarantined:
                    stock.QuarantinedQuantity += request.Quantity;
                    stock.QuarantinedCostValue = (stock.QuarantinedCostValue ?? 0m) + costDelta;
                    break;
                case StockDisposition.WrittenOff:
                    stock.WrittenOffQuantity += request.Quantity;
                    stock.WrittenOffCostValue = (stock.WrittenOffCostValue ?? 0m) + costDelta;
                    break;
            }

            stock.LastUpdatedAt = DateTime.UtcNow;
            stock.UpdatedAt = DateTime.UtcNow;

            // Write inventory ledger row for the source side (quantity after = destination bucket total is not tracked in ledger;
            // the ledger tracks sellable movements only for Phase A invariant preservation).
            var movementType = request.To switch
            {
                StockDisposition.Damaged => MovementType.DamagedStock,
                StockDisposition.Quarantined => MovementType.DamagedStock,
                StockDisposition.WrittenOff => MovementType.WriteOff,
                StockDisposition.Sellable => MovementType.Reinstatement,
                _ => MovementType.DamagedStock
            };

            _db.InventoryLedger.Add(new InventoryLedger
            {
                TenantId = tenantId,
                ProductVariantId = request.ProductVariantId,
                MovementType = movementType,
                ReferenceId = stock.Id,
                QuantityBefore = request.From == StockDisposition.Sellable ? stock.QuantityOnHand + request.Quantity : stock.QuantityOnHand,
                QuantityChange = request.From == StockDisposition.Sellable ? -request.Quantity
                                : request.To == StockDisposition.Sellable ? request.Quantity
                                : 0m,
                QuantityAfter = stock.QuantityOnHand,
                UnitCost = unitCost,
                CostDelta = request.From == StockDisposition.Sellable ? -costDelta
                          : request.To == StockDisposition.Sellable ? costDelta
                          : 0m,
                Reason = $"Disposition {request.From} -> {request.To}: {request.Reason}",
                CreatedByUserId = _user.UserId,
                OccurredAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
            });

            await _db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);

            return Result<DisposeStock_Response>.Success(new DisposeStock_Response
            {
                ProductVariantId = request.ProductVariantId,
                SellableAfter = stock.QuantityOnHand,
                DamagedAfter = stock.DamagedQuantity,
                QuarantinedAfter = stock.QuarantinedQuantity,
                WrittenOffAfter = stock.WrittenOffQuantity,
                TotalCostValueAfter = (stock.TotalCostValue ?? 0m)
                                    + (stock.DamagedCostValue ?? 0m)
                                    + (stock.QuarantinedCostValue ?? 0m)
                                    + (stock.WrittenOffCostValue ?? 0m),
            });
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
}