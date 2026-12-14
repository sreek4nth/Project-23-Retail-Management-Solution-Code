using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Entities.Supplier;

namespace BoutiquePOS.Domain.Entities.Purchasing;

public class SupplierBill : TenantAwareEntity
{
    public Guid SupplierId { get; set; }
    public Guid? PurchaseOrderId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public DateOnly BillDate { get; set; }
    public DateTime ReceivedDate { get; set; }
    public SupplierBillState State { get; set; } = SupplierBillState.Draft;
    public decimal SubTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal GrandTotal { get; set; }
    public string? Remarks { get; set; }
    public DateTime? PostedAt { get; set; }
    public Guid? PostedByUserId { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedByUserId { get; set; }
    public string? VoidReason { get; set; }

    public Supplier.Supplier Supplier { get; set; } = null!;
    public ICollection<SupplierBillLineItem> Lines { get; set; } = new List<SupplierBillLineItem>();
}
