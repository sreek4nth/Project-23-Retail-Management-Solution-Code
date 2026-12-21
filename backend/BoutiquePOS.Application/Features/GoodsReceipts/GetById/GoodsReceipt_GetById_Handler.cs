using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.GoodsReceipts.GetById;

public class GoodsReceipt_GetById_Query : IRequest<Result<GoodsReceipt_GetById_Response>>
{
    public Guid GoodsReceiptId { get; set; }
}

public class GoodsReceipt_LineItem_Response
{
    public Guid GoodsReceiptLineItemId { get; set; }
    public Guid PurchaseOrderLineItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public decimal ReceivedQuantity { get; set; }
    public decimal FreeQuantity { get; set; }   // W3 slice 3
    // W2 slice 4b: the receipt in the ordered unit (null = base unit).
    public string? EnteredUnitCode { get; set; }
    public decimal? EnteredQuantity { get; set; }
    public decimal ActualCostPrice { get; set; }
    public string? QualityRemarks { get; set; }
}

public class GoodsReceipt_GetById_Response
{
    public Guid GoodsReceiptId { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public DateOnly ReceivedDate { get; set; }
    public string? Remarks { get; set; }
    public List<GoodsReceipt_LineItem_Response> LineItems { get; set; } = new();
    public DateTime CreatedAt { get; set; }
    // W3 slice 1: where the goods were received (null before W3 / without shops).
    public string? ReceivingKind { get; set; }
    public string? ReceivingLabel { get; set; }
}

public class GoodsReceipt_GetById_Handler
    : IRequestHandler<GoodsReceipt_GetById_Query, Result<GoodsReceipt_GetById_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public GoodsReceipt_GetById_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<GoodsReceipt_GetById_Response>> Handle(
        GoodsReceipt_GetById_Query query, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var gr = await _db.GoodsReceipts
            .Include(g => g.PurchaseOrder)
            .Include(g => g.LineItems).ThenInclude(li => li.PurchaseOrderLineItem).ThenInclude(pli => pli.ProductVariant)
            .FirstOrDefaultAsync(g => g.Id == query.GoodsReceiptId && g.TenantId == tenantId, cancellationToken);

        if (gr is null)
            return Result<GoodsReceipt_GetById_Response>.Failure("Goods receipt not found.");

        var response = new GoodsReceipt_GetById_Response
        {
            GoodsReceiptId  = gr.Id,
            ReceiptNumber   = gr.ReceiptNumber,
            PurchaseOrderId = gr.PurchaseOrderId,
            PoNumber        = gr.PurchaseOrder.PoNumber,
            ReceivedDate    = gr.ReceivedDate,
            Remarks         = gr.Remarks,
            CreatedAt       = gr.CreatedAt,
            ReceivingKind   = gr.ReceivingLocationKind?.ToString(),
            ReceivingLabel  = gr.ReceivingLocationId is Guid placeId
                ? gr.ReceivingLocationKind == BoutiquePOS.Domain.Entities.Inventory.StockLocationKind.Godown
                    ? await _db.Godowns.AsNoTracking().Where(g => g.TenantId == tenantId && g.Id == placeId).Select(g => g.Code + " – " + g.Name + " (godown)").FirstOrDefaultAsync(cancellationToken)
                    : await _db.Shops.AsNoTracking().Where(s => s.TenantId == tenantId && s.Id == placeId).Select(s => s.Code + " – " + s.Name).FirstOrDefaultAsync(cancellationToken)
                : null,
            LineItems = gr.LineItems.Select(li => new GoodsReceipt_LineItem_Response
            {
                GoodsReceiptLineItemId  = li.Id,
                PurchaseOrderLineItemId = li.PurchaseOrderLineItemId,
                ProductVariantId        = li.PurchaseOrderLineItem.ProductVariantId,
                Sku                     = li.PurchaseOrderLineItem.ProductVariant.Sku,
                ReceivedQuantity        = li.ReceivedQuantity,
                FreeQuantity            = li.FreeQuantity,
                EnteredUnitCode         = li.EnteredUnitCode,
                EnteredQuantity         = li.EnteredQuantity,
                ActualCostPrice         = li.ActualCostPrice,
                QualityRemarks          = li.QualityRemarks,
            }).ToList(),
        };

        return Result<GoodsReceipt_GetById_Response>.Success(response);
    }
}

