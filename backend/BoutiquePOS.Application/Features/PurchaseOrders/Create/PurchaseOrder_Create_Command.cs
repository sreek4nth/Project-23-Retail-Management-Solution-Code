using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Create;

public class PurchaseOrder_Create_Command : IRequest<Result<PurchaseOrder_Create_Response>>
{
    public Guid SupplierId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public string? Remarks { get; set; }
    public List<PurchaseOrder_LineItem_Dto> LineItems { get; set; } = new();
}

public class PurchaseOrder_LineItem_Dto
{
    public Guid ProductVariantId { get; set; }
    public int OrderedQuantity { get; set; }
    public decimal ExpectedCostPrice { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
}
