using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseReturns;

// C4 final run, G-04: read model for the minimal purchase-return screen on a goods
// receipt - what can still be returned per line, and the returns already posted.
public class GetPurchaseReturnsForReceipt_Query : IRequest<Result<GetPurchaseReturnsForReceipt_Response>>
{
    public Guid GoodsReceiptId { get; set; }
}

public class PurchaseReturnEligibleLine
{
    public Guid GoodsReceiptLineItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public decimal ReceivedQuantity { get; set; }
    public decimal ReturnedQuantity { get; set; }
    public decimal EligibleQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal QuantityOnHand { get; set; }
}

public class PurchaseReturnSummaryLine
{
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public decimal ReturnedQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal CostValue { get; set; }
}

public class PurchaseReturnSummary
{
    public Guid PurchaseReturnId { get; set; }
    public string ReturnNumber { get; set; } = string.Empty;
    public DateOnly ReturnDate { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public decimal TotalQuantity { get; set; }
    public decimal TotalCostValue { get; set; }
    public DateTime? PostedAt { get; set; }
    public List<PurchaseReturnSummaryLine> Lines { get; set; } = new();
}

public class GetPurchaseReturnsForReceipt_Response
{
    public Guid GoodsReceiptId { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public List<PurchaseReturnEligibleLine> Lines { get; set; } = new();
    public List<PurchaseReturnSummary> Returns { get; set; } = new();
}

public class GetPurchaseReturnsForReceipt_Handler
    : IRequestHandler<GetPurchaseReturnsForReceipt_Query, Result<GetPurchaseReturnsForReceipt_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public GetPurchaseReturnsForReceipt_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<GetPurchaseReturnsForReceipt_Response>> Handle(
        GetPurchaseReturnsForReceipt_Query query, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var gr = await _db.GoodsReceipts.AsNoTracking()
            .Where(g => g.Id == query.GoodsReceiptId && g.TenantId == tenantId)
            .Select(g => new { g.Id, g.ReceiptNumber, g.PurchaseOrder.SupplierId })
            .FirstOrDefaultAsync(ct);
        if (gr is null)
            return Result<GetPurchaseReturnsForReceipt_Response>.Failure("Goods receipt not found.");

        var lines = await _db.GoodsReceiptLineItems.AsNoTracking()
            .Where(l => l.GoodsReceiptId == gr.Id && l.TenantId == tenantId)
            .Select(l => new
            {
                l.Id,
                l.PurchaseOrderLineItem.ProductVariantId,
                Sku = l.PurchaseOrderLineItem.ProductVariant.Sku,
                // W3 slice 3: free units received can be returned too.
                ReceivedQuantity = l.ReceivedQuantity + l.FreeQuantity,
                l.ActualCostPrice,
            })
            .ToListAsync(ct);
        var lineIds = lines.Select(l => (Guid?)l.Id).ToList();
        var variantIds = lines.Select(l => l.ProductVariantId).Distinct().ToList();

        var returnedByLine = await _db.PurchaseReturnLineItems.AsNoTracking()
            .Where(r => lineIds.Contains(r.GoodsReceiptLineItemId) && r.PurchaseReturn.State == PurchaseReturnState.Posted)
            .GroupBy(r => r.GoodsReceiptLineItemId)
            .Select(g => new { LineId = g.Key, Qty = g.Sum(x => x.ReturnedQuantity) })
            .ToListAsync(ct);
        var onHand = await _db.InventoryStocks.AsNoTracking()
            .Where(s => s.TenantId == tenantId && variantIds.Contains(s.ProductVariantId))
            .Select(s => new { s.ProductVariantId, s.QuantityOnHand })
            .ToListAsync(ct);

        var response = new GetPurchaseReturnsForReceipt_Response
        {
            GoodsReceiptId = gr.Id,
            ReceiptNumber = gr.ReceiptNumber,
            SupplierId = gr.SupplierId,
            Lines = lines.Select(l =>
            {
                var returned = returnedByLine.FirstOrDefault(r => r.LineId == l.Id)?.Qty ?? 0m;
                return new PurchaseReturnEligibleLine
                {
                    GoodsReceiptLineItemId = l.Id,
                    ProductVariantId = l.ProductVariantId,
                    Sku = l.Sku,
                    ReceivedQuantity = l.ReceivedQuantity,
                    ReturnedQuantity = returned,
                    EligibleQuantity = Math.Max(l.ReceivedQuantity - returned, 0m),
                    UnitCost = l.ActualCostPrice,
                    QuantityOnHand = onHand.FirstOrDefault(s => s.ProductVariantId == l.ProductVariantId)?.QuantityOnHand ?? 0m,
                };
            }).ToList(),
        };

        var returns = await _db.PurchaseReturns.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.GoodsReceiptId == gr.Id)
            .OrderBy(r => r.PostedAt)
            .Select(r => new PurchaseReturnSummary
            {
                PurchaseReturnId = r.Id,
                ReturnNumber = r.ReturnNumber,
                ReturnDate = r.ReturnDate,
                Reason = r.Reason,
                State = r.State.ToString(),
                TotalQuantity = r.TotalQuantity,
                TotalCostValue = r.TotalCostValue,
                PostedAt = r.PostedAt,
                Lines = r.Lines.OrderBy(x => x.LineNumber).Select(x => new PurchaseReturnSummaryLine
                {
                    ProductVariantId = x.ProductVariantId,
                    Sku = _db.ProductVariants.Where(v => v.Id == x.ProductVariantId).Select(v => v.Sku).FirstOrDefault() ?? string.Empty,
                    ReturnedQuantity = x.ReturnedQuantity,
                    UnitCost = x.UnitCost,
                    CostValue = x.CostValue,
                }).ToList(),
            })
            .ToListAsync(ct);
        response.Returns = returns;

        return Result<GetPurchaseReturnsForReceipt_Response>.Success(response);
    }
}
