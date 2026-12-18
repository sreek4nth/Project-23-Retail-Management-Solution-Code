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

    /// <summary>
    /// W1 slice 6c: optional unit (a unit set on the item). When given, EnteredQuantity is in that unit,
    /// the server converts it exactly to OrderedQuantity (base unit). Expected cost stays per base unit.
    /// </summary>
    public Guid? UnitId { get; set; }
    public decimal? EnteredQuantity { get; set; }
}
