using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.PurchaseOrders.GetById;

public class PurchaseOrder_GetById_Query : IRequest<Result<PurchaseOrder_GetById_Response>>
{
    public Guid PurchaseOrderId { get; set; }
}

public class PurchaseOrder_LineItem_Response
{
    public Guid PurchaseOrderLineItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public decimal OrderedQuantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal PendingQuantity { get; set; }
    public decimal ExpectedCostPrice { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public decimal LineTotal { get; set; }

    // W1 slice 6c: product of the item (to load its units) and the unit typed in (null = base unit).
    public Guid ProductId { get; set; }
    public string? EnteredUnitCode { get; set; }
    public decimal? EnteredUnitFactor { get; set; }
    public decimal? EnteredQuantity { get; set; }
}

public class PurchaseOrder_GetById_Response
{
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public PurchaseOrderStatus Status { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public string? Remarks { get; set; }
    public decimal TotalExpectedCost { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? ClosedAt { get; set; }
    public bool IsDirectPurchase { get; set; }   // W3 slice 2
    public List<PurchaseOrder_LineItem_Response> LineItems { get; set; } = new();
}

public class PurchaseOrder_GetById_Handler
    : IRequestHandler<PurchaseOrder_GetById_Query, Result<PurchaseOrder_GetById_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public PurchaseOrder_GetById_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<PurchaseOrder_GetById_Response>> Handle(
        PurchaseOrder_GetById_Query query, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var po = await _db.PurchaseOrders
            .Include(p => p.Supplier)
            .Include(p => p.LineItems).ThenInclude(li => li.ProductVariant)
            .Include(p => p.LineItems).ThenInclude(li => li.GoodsReceiptLineItems)
            .FirstOrDefaultAsync(p => p.Id == query.PurchaseOrderId && p.TenantId == tenantId, cancellationToken);

        if (po is null)
            return Result<PurchaseOrder_GetById_Response>.Failure("Purchase order not found.");

        var response = new PurchaseOrder_GetById_Response
        {
            PurchaseOrderId      = po.Id,
            PoNumber             = po.PoNumber,
            SupplierId           = po.SupplierId,
            SupplierName         = po.Supplier.Name,
            Status               = po.Status,
            OrderDate            = po.OrderDate,
            ExpectedDeliveryDate = po.ExpectedDeliveryDate,
            Remarks              = po.Remarks,
            TotalExpectedCost    = po.TotalExpectedCost,
            SubmittedAt          = po.SubmittedAt,
            ApprovedAt           = po.ApprovedAt,
            CancelledAt          = po.CancelledAt,
            CancellationReason   = po.CancellationReason,
            ClosedAt             = po.ClosedAt,
            IsDirectPurchase     = po.IsDirectPurchase,
            LineItems = po.LineItems.Select(li =>
            {
                var received = li.GoodsReceiptLineItems.Sum(g => g.ReceivedQuantity);
                return new PurchaseOrder_LineItem_Response
                {
                    PurchaseOrderLineItemId = li.Id,
                    ProductVariantId        = li.ProductVariantId,
                    Sku                     = li.ProductVariant.Sku,
                    OrderedQuantity         = li.OrderedQuantity,
                    ReceivedQuantity        = received,
                    PendingQuantity         = li.OrderedQuantity - received,
                    ExpectedCostPrice       = li.ExpectedCostPrice,
                    ExpectedDeliveryDate    = li.ExpectedDeliveryDate,
                    LineTotal               = li.LineTotal,
                    ProductId               = li.ProductVariant.ProductId,   // W1 slice 6c
                    EnteredUnitCode         = li.EnteredUnitCode,
                    EnteredUnitFactor       = li.EnteredUnitFactor,
                    EnteredQuantity         = li.EnteredQuantity,
                };
            }).ToList(),
        };

        return Result<PurchaseOrder_GetById_Response>.Success(response);
    }
}

