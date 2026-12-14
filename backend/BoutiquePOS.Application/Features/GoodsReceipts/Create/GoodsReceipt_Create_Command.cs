using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.GoodsReceipts.Create;

public class GoodsReceipt_Create_Command : IRequest<Result<GoodsReceipt_Create_Response>>
{
    public Guid PurchaseOrderId { get; set; }
    public DateOnly ReceivedDate { get; set; }
    public string? Remarks { get; set; }
    public List<GoodsReceipt_LineItem_Dto> LineItems { get; set; } = new();
}

public class GoodsReceipt_LineItem_Dto
{
    public Guid PurchaseOrderLineItemId { get; set; }
    public int ReceivedQuantity { get; set; }
    public decimal ActualCostPrice { get; set; }
    public string? QualityRemarks { get; set; }
}
