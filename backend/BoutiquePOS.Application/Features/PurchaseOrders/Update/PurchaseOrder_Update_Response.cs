using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Update;

public class PurchaseOrder_Update_Response
{
    public Guid PurchaseOrderId { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public PurchaseOrderStatus Status { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public decimal TotalExpectedCost { get; set; }
    public int LineItemCount { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
