using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Purchasing;

public class PurchaseReturn : TenantAwareEntity
{
    public Guid SupplierId { get; set; }
    public Guid? GoodsReceiptId { get; set; }
    public Guid? SupplierBillId { get; set; }
    public string ReturnNumber { get; set; } = string.Empty;
    public DateOnly ReturnDate { get; set; }
    public PurchaseReturnState State { get; set; } = PurchaseReturnState.Draft;
    public string Reason { get; set; } = string.Empty;
    public decimal TotalQuantity { get; set; }
    public decimal TotalCostValue { get; set; }
    public DateTime? PostedAt { get; set; }
    public Guid? PostedByUserId { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedByUserId { get; set; }
    public string? VoidReason { get; set; }

    public Supplier.Supplier Supplier { get; set; } = null!;
    public ICollection<PurchaseReturnLineItem> Lines { get; set; } = new List<PurchaseReturnLineItem>();
}
