using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Reconciliation;

public class PurchaseOrder_Reconciliation_Query : IRequest<Result<PurchaseOrder_Reconciliation_Response>>
{
    public Guid PurchaseOrderId { get; set; }
}

public class PurchaseOrder_Reconciliation_Line
{
    public Guid PurchaseOrderLineItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public decimal OrderedQuantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal PendingQuantity { get; set; }
    public decimal ExpectedCostPrice { get; set; }

    /// <summary>Quantity-weighted average of ActualCostPrice across all receipts for this line. Null if nothing received yet.</summary>
    public decimal? AverageActualCostPrice { get; set; }

    /// <summary>(AverageActualCostPrice - ExpectedCostPrice) x ReceivedQuantity. Positive = paid more than expected.</summary>
    public decimal CostVarianceAmount { get; set; }

    // W3 slice 2 (W3-01: ordered / received / billed / returned derived separately).
    /// <summary>Quantity on posted supplier bills matched to this line's receipts.</summary>
    public decimal BilledQuantity { get; set; }
    /// <summary>Quantity on bills waiting for a price/quantity discrepancy decision (not payable yet).</summary>
    public decimal BillingOnHoldQuantity { get; set; }
    /// <summary>Received but not yet on a posted bill.</summary>
    public decimal NotBilledQuantity { get; set; }
    /// <summary>Quantity on posted purchase returns against this line's receipts.</summary>
    public decimal ReturnedQuantity { get; set; }
    /// <summary>W3 slice 3: free units received on this line (not counted against the order).</summary>
    public decimal FreeReceivedQuantity { get; set; }
    /// <summary>Received (paid + free) minus returned: what this order added to stock.</summary>
    public decimal NetReceivedQuantity { get; set; }
}

public class PurchaseOrder_Reconciliation_Response
{
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public PurchaseOrderStatus Status { get; set; }
    public List<PurchaseOrder_Reconciliation_Line> Lines { get; set; } = new();
    public decimal TotalCostVariance { get; set; }
    public bool IsDirectPurchase { get; set; }   // W3 slice 2
}

public class PurchaseOrder_Reconciliation_Handler
    : IRequestHandler<PurchaseOrder_Reconciliation_Query, Result<PurchaseOrder_Reconciliation_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public PurchaseOrder_Reconciliation_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<PurchaseOrder_Reconciliation_Response>> Handle(
        PurchaseOrder_Reconciliation_Query query, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var po = await _db.PurchaseOrders
            .Include(p => p.LineItems).ThenInclude(li => li.ProductVariant)
            .Include(p => p.LineItems).ThenInclude(li => li.GoodsReceiptLineItems)
            .FirstOrDefaultAsync(p => p.Id == query.PurchaseOrderId && p.TenantId == tenantId, cancellationToken);

        if (po is null)
            return Result<PurchaseOrder_Reconciliation_Response>.Failure("Purchase order not found.");

        // W3 slice 2: billed (posted / on hold) and returned quantities per order line, read from the
        // bill lines and purchase return lines linked to this order's receipt lines.
        var receiptLineIds = po.LineItems.SelectMany(li => li.GoodsReceiptLineItems).Select(g => g.Id).ToList();
        var billed = await _db.SupplierBillLineItems.AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.MatchedGoodsReceiptLineItemId != null
                        && receiptLineIds.Contains(b.MatchedGoodsReceiptLineItemId.Value)
                        && b.SupplierBill.State != SupplierBillState.Voided)
            .Select(b => new { ReceiptLineId = b.MatchedGoodsReceiptLineItemId!.Value, b.BilledQuantity, b.SupplierBill.State })
            .ToListAsync(cancellationToken);
        var returned = await _db.PurchaseReturnLineItems.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.GoodsReceiptLineItemId != null
                        && receiptLineIds.Contains(r.GoodsReceiptLineItemId.Value)
                        && r.PurchaseReturn.State == PurchaseReturnState.Posted)
            .Select(r => new { ReceiptLineId = r.GoodsReceiptLineItemId!.Value, r.ReturnedQuantity })
            .ToListAsync(cancellationToken);

        var lines = po.LineItems.Select(li =>
        {
            var receipts = li.GoodsReceiptLineItems.ToList();
            var receivedQty = receipts.Sum(r => r.ReceivedQuantity);

            decimal? avgActualCost = receipts.Count == 0
                ? null
                : receipts.Sum(r => r.ReceivedQuantity * r.ActualCostPrice) / receivedQty;

            var variance = avgActualCost.HasValue
                ? (avgActualCost.Value - li.ExpectedCostPrice) * receivedQty
                : 0m;

            var ids = receipts.Select(r => r.Id).ToHashSet();
            var billedQty = billed.Where(b => ids.Contains(b.ReceiptLineId) && b.State == SupplierBillState.Posted).Sum(b => b.BilledQuantity);
            var onHoldQty = billed.Where(b => ids.Contains(b.ReceiptLineId) && b.State != SupplierBillState.Posted).Sum(b => b.BilledQuantity);
            var returnedQty = returned.Where(r => ids.Contains(r.ReceiptLineId)).Sum(r => r.ReturnedQuantity);

            return new PurchaseOrder_Reconciliation_Line
            {
                BilledQuantity          = billedQty,
                BillingOnHoldQuantity   = onHoldQty,
                NotBilledQuantity       = receivedQty - billedQty,
                ReturnedQuantity        = returnedQty,
                FreeReceivedQuantity    = receipts.Sum(r => r.FreeQuantity),
                NetReceivedQuantity     = receivedQty + receipts.Sum(r => r.FreeQuantity) - returnedQty,
                PurchaseOrderLineItemId = li.Id,
                ProductVariantId        = li.ProductVariantId,
                Sku                     = li.ProductVariant.Sku,
                OrderedQuantity         = li.OrderedQuantity,
                ReceivedQuantity        = receivedQty,
                PendingQuantity         = li.OrderedQuantity - receivedQty,
                ExpectedCostPrice       = li.ExpectedCostPrice,
                AverageActualCostPrice  = avgActualCost,
                CostVarianceAmount      = variance,
            };
        }).ToList();

        return Result<PurchaseOrder_Reconciliation_Response>.Success(new PurchaseOrder_Reconciliation_Response
        {
            PurchaseOrderId   = po.Id,
            PoNumber          = po.PoNumber,
            Status            = po.Status,
            Lines             = lines,
            TotalCostVariance = lines.Sum(l => l.CostVarianceAmount),
            IsDirectPurchase  = po.IsDirectPurchase,
        });
    }
}

