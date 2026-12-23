using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Returns.Common;

/// <summary>
/// C4 ADR 007 Step 3a - the posting core extracted from ProcessReturn_Handler, with NO
/// behaviour change (existing ProcessReturn tests must stay green against this).
/// Covers: SaleReturn header creation, approval-token consumption, SaleReturnItem +
/// RefundReservation creation per line, inventory reversal (weighted-average cost
/// merge), InventoryLedger and ReturnLedger rows, and the zero-refundable ->
/// Completed status shortcut.
///
/// All validation (sale lookup, FOR UPDATE row lock, ReturnQuoteBuilder eligibility,
/// cashier return limit + token lookup/verification) stays in the caller - this is
/// posting only, so ProcessExchange's return leg (ADR 007) can call it too once that
/// validation has been done for the exchange context.
/// </summary>
public static class ReturnPostingService
{
    public sealed record Input(
        Guid TenantId,
        Guid UserId,
        Guid OriginalSaleId,
        string? OriginalInvoiceNumber,
        string ReturnReason,
        string? Notes,
        ReturnQuoteBuilder.Quote Quote,
        Domain.Entities.Billing.ApprovalToken? ApprovalToken,
        // C4 final run (D.4): per sale line; missing = Resellable (exchanges pass none).
        IReadOnlyDictionary<Guid, SaleReturnDisposition>? Dispositions = null,
        // W2 slice 2a (GAP-W1-021): from the processing user's shift.
        Guid? ShopId = null,
        Guid? CounterId = null,
        // W4 slice 7: where the goods go back (null = the return's shop, as before) and the delivery it belongs to.
        BoutiquePOS.Application.Common.Inventory.StockPlace? ReturnPlace = null,
        Guid? DeliveryTaskId = null);

    public sealed record Output(
        SaleReturn SaleReturn,
        List<SaleReturnItem> SaleReturnItems,
        List<RefundReservation> RefundReservations,
        List<ProcessReturn_ItemResponse> ItemResponses,
        decimal TotalRefundable,
        // W5.1-0c (F-47): how much of the return value lowered the customer's dues on this bill, and the
        // money that can still be paid back (TotalRefundable - DuesLowered).
        decimal DuesLowered = 0m,
        decimal MoneyRefundable = 0m);

    public static async Task<Result<Output>> PostAsync(
        IAppDbContext context,
        Input input,
        CancellationToken cancellationToken)
    {
        var tenantId = input.TenantId;
        var userId = input.UserId;
        var quote = input.Quote;
        var totalRefundable = quote.TotalRefundable;
        var approvalToken = input.ApprovalToken;

        // W5.1-0c (F-47): a return on a bill the customer has not fully paid lowers the dues first; only the
        // rest is money to pay back. The bill's due rows are locked so a collection or another return of the
        // same bill waits for this one.
        var owed = await CreditReturnRule.OutstandingAsync(context, tenantId, input.OriginalSaleId, lockRows: true, cancellationToken);
        var duesLowered = Math.Min(totalRefundable, owed.Amount);
        var leftToLower = duesLowered;

        // 5. Create SaleReturn header
        var saleReturn = new SaleReturn
        {
            TenantId              = tenantId,
            OriginalSaleId        = input.OriginalSaleId,
            ReturnDate            = DateTime.UtcNow,
            ReturnReason          = input.ReturnReason.Trim(),
            Status                = ReturnStatus.Pending,
            TotalRefundableAmount = totalRefundable,
            ProcessedByUserId     = userId,
            Notes                 = input.Notes?.Trim(),
            ReturnApprovalTokenId = approvalToken?.Id,
            ShopId                = input.ShopId,
            CounterId             = input.CounterId,
            ReturnLocationKind    = input.ReturnPlace?.Kind,
            ReturnLocationId      = input.ReturnPlace?.LocationId,
            DeliveryTaskId        = input.DeliveryTaskId,
        };

        // 5b. C4 P0-5: consume the token atomically (single use). The conditional
        //     update only succeeds while ConsumedAt IS NULL, so two concurrent returns
        //     presenting the same token cannot both pass. Runs inside the caller's
        //     transaction: if anything below fails, the consumption rolls back with it.
        if (approvalToken is not null)
        {
            var consumedAt = DateTime.UtcNow;
            var consumed = await context.ApprovalTokens
                .Where(t => t.Id == approvalToken.Id
                         && t.TenantId == tenantId
                         && t.ConsumedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.ConsumedAt, consumedAt)
                    .SetProperty(t => t.ReferenceEntityType, "SaleReturn")
                    .SetProperty(t => t.ReferenceEntityId, saleReturn.Id),
                    cancellationToken);
            if (consumed != 1)
                return Result<Output>.Failure(
                    "Manager approval has already been used.", ReturnErrorCodes.ApprovalInvalid);
        }

        // Tracked only once every authorization check has passed (done by the caller).
        context.SaleReturns.Add(saleReturn);

        // 6. Create SaleReturnItems + inventory reversal for each line
        var returnItemResponses = new List<ProcessReturn_ItemResponse>();
        var saleReturnItems = new List<SaleReturnItem>();
        var refundReservations = new List<RefundReservation>();

        foreach (var quoteLine in quote.Lines)
        {
            var saleItem = quoteLine.SaleItem;
            var returnQuantity = quoteLine.ReturnQuantity;
            var disposition = input.Dispositions is not null
                && input.Dispositions.TryGetValue(quoteLine.SaleItemId, out var d)
                    ? d : SaleReturnDisposition.Resellable;

            // C4 P0-1: refund = allocated share of the posted line (taxable + GST),
            // not ReturnQuantity x UnitPrice. Snapshots are the rounded allocated
            // amounts, so SUM(TaxableAmountSnapshot + GstAmountSnapshot) over a fully
            // returned line equals the posted SaleItem.LineTotal exactly.
            var lineTotal             = quoteLine.Allocation.RefundAmount;
            var gstAmountSnapshot     = (decimal?)quoteLine.Allocation.GstAmount;
            var taxableAmountSnapshot = (decimal?)quoteLine.Allocation.TaxableAmount;

            var returnItem = new SaleReturnItem
            {
                TenantId           = tenantId,
                SaleReturnId       = saleReturn.Id,
                OriginalSaleItemId = quoteLine.SaleItemId,
                ProductVariantId   = saleItem.ProductVariantId,
                ReturnQuantity     = returnQuantity,
                UnitPrice          = saleItem.UnitPrice,
                LineTotal          = lineTotal,
                // C4 costing: snapshot from ORIGINAL sale line, never from current
                // stock or tax config. Unknown cost (pre-C4 sale) propagates as NULL.
                UnitCostSnapshot      = saleItem.UnitCostSnapshot,
                GstRateSnapshot       = saleItem.GstRate,
                GstAmountSnapshot     = gstAmountSnapshot,
                TaxableAmountSnapshot = taxableAmountSnapshot,
                TaxInclusiveSnapshot  = saleItem.TaxInclusiveSnapshot,
                Disposition           = disposition,
            };
            // W2 slice 4b (GAP-W1-026): keep the return in the unit the line was sold in.
            var returnUnit = BoutiquePOS.Application.Features.Units.LineUnits.FromOriginal(
                saleItem.EnteredUnitCode, saleItem.EnteredUnitFactor, returnQuantity);
            returnItem.EnteredUnitCode   = returnUnit?.Code;
            returnItem.EnteredUnitFactor = returnUnit?.Factor;
            returnItem.EnteredQuantity   = returnUnit?.EnteredQuantity;
            context.SaleReturnItems.Add(returnItem);
            saleReturnItems.Add(returnItem);

            // 6b. C4 Phase B - create the Pending RefundReservation for this line.
            // One row per SaleReturnItem, whole-line, immutable ReservedAmount.
            // A zero-value line (e.g. fully discounted) has no money to refund: no
            // reservation is created, because a RefundTransaction must be > 0 and the
            // reservation could never settle.
            // W5.1-0c (F-47): the part of this line that lowered the customer's dues is not money to pay back.
            var lineLowered = Math.Min(leftToLower, lineTotal);
            leftToLower -= lineLowered;
            var lineMoney = lineTotal - lineLowered;
            if (lineMoney > 0m)
            {
                var reservation = new RefundReservation
                {
                    TenantId         = tenantId,
                    SaleReturnItemId = returnItem.Id,
                    ReservedQuantity = returnQuantity,
                    ReservedAmount   = lineMoney,
                    State            = RefundReservationState.Pending,
                    ReservedAt       = DateTime.UtcNow,
                };
                context.RefundReservations.Add(reservation);
                refundReservations.Add(reservation);
            }

            // 7. Reverse inventory: increment stock, merge cost via weighted average
            var inventoryStock = await context.InventoryStocks
                .FirstOrDefaultAsync(s => s.TenantId == tenantId
                                       && s.ProductVariantId == saleItem.ProductVariantId,
                                     cancellationToken);

            var returnedUnitCost = saleItem.UnitCostSnapshot;
            decimal quantityBefore;

            // C4 final run (D.4, ADR-003): a damaged / quarantined return goes into
            // that bucket at the original sale-time cost and never into sellable
            // stock (QuantityOnHand and its value are untouched). The ledger row is
            // DamagedStock with zero sellable change, as for a disposition move.
            if (disposition != SaleReturnDisposition.Resellable)
            {
                if (inventoryStock is null)
                {
                    inventoryStock = new InventoryStock
                    {
                        TenantId         = tenantId,
                        ProductVariantId = saleItem.ProductVariantId,
                        QuantityOnHand   = 0m,
                        LastUpdatedAt    = DateTime.UtcNow
                    };
                    context.InventoryStocks.Add(inventoryStock);
                }
                var bucketValue = returnedUnitCost.HasValue ? returnQuantity * returnedUnitCost.Value : (decimal?)null;
                if (disposition == SaleReturnDisposition.Damaged)
                {
                    var hadUnknown = inventoryStock.DamagedQuantity > 0m && !inventoryStock.DamagedCostValue.HasValue;
                    inventoryStock.DamagedQuantity += returnQuantity;
                    inventoryStock.DamagedCostValue = hadUnknown || !bucketValue.HasValue
                        ? null : (inventoryStock.DamagedCostValue ?? 0m) + bucketValue.Value;
                }
                else
                {
                    var hadUnknown = inventoryStock.QuarantinedQuantity > 0m && !inventoryStock.QuarantinedCostValue.HasValue;
                    inventoryStock.QuarantinedQuantity += returnQuantity;
                    inventoryStock.QuarantinedCostValue = hadUnknown || !bucketValue.HasValue
                        ? null : (inventoryStock.QuarantinedCostValue ?? 0m) + bucketValue.Value;
                }
                inventoryStock.LastUpdatedAt = DateTime.UtcNow;
                inventoryStock.UpdatedAt     = DateTime.UtcNow;

                var damagedLedger = new InventoryLedger
                {
                    TenantId         = tenantId,
                    ProductVariantId = saleItem.ProductVariantId,
                    MovementType     = MovementType.DamagedStock,
                    ReferenceId      = saleReturn.Id,
                    QuantityBefore   = inventoryStock.QuantityOnHand,
                    QuantityChange   = 0m,
                    QuantityAfter    = inventoryStock.QuantityOnHand,
                    UnitCost         = returnedUnitCost,
                    CostDelta        = 0m,
                    Reason           = disposition == SaleReturnDisposition.Damaged
                        ? $"Return - {returnQuantity} units returned damaged (Invoice {input.OriginalInvoiceNumber})"
                        : $"Returned damaged - quarantined: {returnQuantity} units (Invoice {input.OriginalInvoiceNumber})",
                    CreatedByUserId  = userId,
                    OccurredAt       = DateTime.UtcNow
                };
                context.InventoryLedger.Add(damagedLedger);

                context.ReturnLedger.Add(new ReturnLedger
                {
                    TenantId          = tenantId,
                    SaleReturnId      = saleReturn.Id,
                    OriginalSaleId    = input.OriginalSaleId,
                    ProductVariantId  = saleItem.ProductVariantId,
                    ReturnQuantity    = returnQuantity,
                    UnitPrice         = saleItem.UnitPrice,
                    LineRefundAmount  = lineTotal,
                    ReturnReason      = input.ReturnReason.Trim(),
                    InventoryLedgerId = damagedLedger.Id,
                    MovementType      = MovementType.SaleReturn,
                    ProcessedByUserId = userId,
                    OccurredAt        = DateTime.UtcNow
                });

                returnItemResponses.Add(new ProcessReturn_ItemResponse
                {
                    SaleReturnItemId = returnItem.Id,
                    ProductVariantId = saleItem.ProductVariantId,
                    ProductName      = saleItem.ProductVariant.Product.Name,
                    Sku              = saleItem.ProductVariant.Sku,
                    ReturnQuantity   = returnQuantity,
                    UnitPrice        = saleItem.UnitPrice,
                    LineTotal        = lineTotal
                });
                continue;
            }

            if (inventoryStock is null)
            {
                quantityBefore = 0m;
                inventoryStock = new InventoryStock
                {
                    TenantId         = tenantId,
                    ProductVariantId = saleItem.ProductVariantId,
                    QuantityOnHand   = returnQuantity,
                    AverageCost      = returnedUnitCost,
                    TotalCostValue   = returnedUnitCost.HasValue
                        ? returnQuantity * returnedUnitCost.Value
                        : (decimal?)null,
                    LastUpdatedAt    = DateTime.UtcNow
                };
                context.InventoryStocks.Add(inventoryStock);
            }
            else
            {
                quantityBefore = inventoryStock.QuantityOnHand;
                var newTotalQty = inventoryStock.QuantityOnHand + returnQuantity;

                if (returnedUnitCost.HasValue)
                {
                    var oldAvg = inventoryStock.AverageCost ?? 0m;
                    var newTotalValue = (inventoryStock.QuantityOnHand * oldAvg)
                                      + (returnQuantity * returnedUnitCost.Value);
                    inventoryStock.AverageCost    = newTotalQty > 0m ? newTotalValue / newTotalQty : 0m;
                    inventoryStock.TotalCostValue = newTotalValue;
                }
                else if (inventoryStock.AverageCost.HasValue)
                {
                    inventoryStock.TotalCostValue = inventoryStock.AverageCost.Value * newTotalQty;
                }

                inventoryStock.QuantityOnHand += returnQuantity;
                inventoryStock.LastUpdatedAt   = DateTime.UtcNow;
                inventoryStock.UpdatedAt       = DateTime.UtcNow;
            }

            // 8. Write InventoryLedger row with cost fields
            var ledgerUnitCost  = returnedUnitCost;
            var ledgerCostDelta = ledgerUnitCost.HasValue
                ? returnQuantity * ledgerUnitCost.Value
                : (decimal?)null;

            var ledgerEntry = new InventoryLedger
            {
                TenantId         = tenantId,
                ProductVariantId = saleItem.ProductVariantId,
                MovementType     = MovementType.SaleReturn,
                ReferenceId      = saleReturn.Id,
                QuantityBefore   = quantityBefore,
                QuantityChange   = returnQuantity,
                QuantityAfter    = inventoryStock.QuantityOnHand,
                UnitCost         = ledgerUnitCost,
                CostDelta        = ledgerCostDelta,
                Reason           = $"Return - {returnQuantity} units returned (Invoice {input.OriginalInvoiceNumber})",
                CreatedByUserId  = userId,
                OccurredAt       = DateTime.UtcNow
            };
            context.InventoryLedger.Add(ledgerEntry);

            // 9. Write ReturnLedger row (cross-reference, no cost fields there)
            context.ReturnLedger.Add(new ReturnLedger
            {
                TenantId          = tenantId,
                SaleReturnId      = saleReturn.Id,
                OriginalSaleId    = input.OriginalSaleId,
                ProductVariantId  = saleItem.ProductVariantId,
                ReturnQuantity    = returnQuantity,
                UnitPrice         = saleItem.UnitPrice,
                LineRefundAmount  = lineTotal,
                ReturnReason      = input.ReturnReason.Trim(),
                InventoryLedgerId = ledgerEntry.Id,
                MovementType      = MovementType.SaleReturn,
                ProcessedByUserId = userId,
                OccurredAt        = DateTime.UtcNow
            });

            returnItemResponses.Add(new ProcessReturn_ItemResponse
            {
                SaleReturnItemId = returnItem.Id,
                ProductVariantId = saleItem.ProductVariantId,
                ProductName      = saleItem.ProductVariant.Product.Name,
                Sku              = saleItem.ProductVariant.Sku,
                ReturnQuantity   = returnQuantity,
                UnitPrice        = saleItem.UnitPrice,
                LineTotal        = lineTotal
            });
        }

        // 9a. W5.1-0c (F-47): the dues lowered by this return, as a new row in the books of the bill's due.
        if (duesLowered > 0m && owed.CustomerId is Guid customerId)
        {
            var balance = await context.CustomerLedgers
                .Where(l => l.TenantId == tenantId && l.CustomerId == customerId && l.State == CustomerLedgerState.Posted)
                .SumAsync(l => (decimal?)l.AmountDelta, cancellationToken) ?? 0m;
            context.CustomerLedgers.Add(new CustomerLedger
            {
                TenantId        = tenantId,
                CustomerId      = customerId,
                ShopId          = owed.ShopId,
                LegalEntityId   = owed.LegalEntityId,
                AmountDelta     = -duesLowered,
                BalanceAfter    = balance - duesLowered,
                State           = CustomerLedgerState.Posted,
                ReferenceType   = CreditReturnRule.LedgerReferenceType,
                ReferenceId     = saleReturn.Id,
                PostedAt        = DateTime.UtcNow,
                CreatedByUserId = userId,
                Notes           = $"Return on unpaid bill {input.OriginalInvoiceNumber}: dues lowered by {duesLowered:0.00}",
                CreatedAt       = DateTime.UtcNow,
            });
        }
        var moneyRefundable = totalRefundable - duesLowered;

        // 9b. Nothing to refund at all (or all of it lowered the dues): the return is complete on creation.
        if (moneyRefundable == 0m)
            saleReturn.Status = ReturnStatus.Completed;

        return Result<Output>.Success(
            new Output(saleReturn, saleReturnItems, refundReservations, returnItemResponses, totalRefundable, duesLowered, moneyRefundable));
    }
}
