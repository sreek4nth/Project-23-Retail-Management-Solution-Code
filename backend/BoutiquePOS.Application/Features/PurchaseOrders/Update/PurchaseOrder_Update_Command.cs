using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.PurchaseOrders.Create;
using MediatR;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Update;

public class PurchaseOrder_Update_Command : IRequest<Result<PurchaseOrder_Update_Response>>
{
    public Guid PurchaseOrderId { get; set; }
    public Guid SupplierId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public string? Remarks { get; set; }

    /// <summary>Full replacement of line items. Draft-only — existing lines are removed and re-created.</summary>
    public List<PurchaseOrder_LineItem_Dto> LineItems { get; set; } = new();
}
