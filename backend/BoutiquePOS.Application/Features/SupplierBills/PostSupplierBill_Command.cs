using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.SupplierBills;

public class PostSupplierBill_Command : IRequest<Result<PostSupplierBill_Response>>
{
    // W3 slice 2: optional Idempotency-Key (the screen always sends one). With a key a retry replays the
    // first result; without one the duplicate bill-number check still refuses a second posting.
    public string? OperationKey { get; set; }
    public Guid SupplierId { get; set; }
    public Guid? PurchaseOrderId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public DateOnly BillDate { get; set; }
    public string? Remarks { get; set; }
    // W3 slice 3 (NR-12, NR-17): bill-level cost parts as printed on the bill (default 0).
    public decimal BillDiscountAmount { get; set; }
    public decimal FreightAmount { get; set; }
    public decimal OtherChargesAmount { get; set; }
    public decimal RoundingAmount { get; set; }
    public List<PostSupplierBill_LineInput> Lines { get; set; } = new();
}

public class PostSupplierBill_LineInput
{
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public decimal BilledQuantity { get; set; }
    public decimal BilledUnitCost { get; set; }
    public decimal LineTaxRate { get; set; }
    public decimal LineTaxAmount { get; set; }
    // W3 slice 3: free units and line discount as printed on the bill (default 0).
    public decimal FreeQuantity { get; set; }
    public decimal LineDiscountAmount { get; set; }
    public Guid? MatchedGoodsReceiptLineItemId { get; set; }
}