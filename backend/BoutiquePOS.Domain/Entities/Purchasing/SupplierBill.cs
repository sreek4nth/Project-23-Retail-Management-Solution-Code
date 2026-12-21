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

    // W3 slice 3 (NR-12, NR-17): cost parts as printed on the supplier's bill, kept separately and
    // frozen at posting. GrandTotal = lines (value - line discount + tax) - bill discount + freight
    // + other charges + rounding.
    public decimal BillDiscountAmount { get; set; }
    public decimal FreightAmount { get; set; }
    public decimal OtherChargesAmount { get; set; }
    public decimal RoundingAmount { get; set; }
    // Landed-cost allocation done at posting under the costing settings in force (DEC-04 open:
    // settings are development values, not accountant-approved). Policy and status are frozen text.
    public string? CostingPolicy { get; set; }
    public string? CostingStatus { get; set; }
    public decimal? AllocationRemainder { get; set; }
    // W3 slice 4 (NR-17): supplier terms frozen when the bill posts (null = no terms recorded).
    public DateOnly? DueDate { get; set; }
    public decimal? TermsCashDiscountPercent { get; set; }
    public DateOnly? CashDiscountUntil { get; set; }

    public Supplier.Supplier Supplier { get; set; } = null!;
    public ICollection<SupplierBillLineItem> Lines { get; set; } = new List<SupplierBillLineItem>();
}
