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
}

public class PurchaseOrder_Reconciliation_Response
{
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public PurchaseOrderStatus Status { get; set; }
    public List<PurchaseOrder_Reconciliation_Line> Lines { get; set; } = new();
    public decimal TotalCostVariance { get; set; }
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

            return new PurchaseOrder_Reconciliation_Line
            {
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
        });
    }
}

