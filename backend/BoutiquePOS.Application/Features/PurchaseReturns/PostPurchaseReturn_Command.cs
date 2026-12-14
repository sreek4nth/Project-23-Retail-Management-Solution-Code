using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.PurchaseReturns;

public class PostPurchaseReturn_Command : IRequest<Result<PostPurchaseReturn_Response>>
{
    public Guid SupplierId { get; set; }
    public Guid? GoodsReceiptId { get; set; }
    public Guid? SupplierBillId { get; set; }
    public DateOnly ReturnDate { get; set; }
    public string Reason { get; set; } = string.Empty;
    public List<PostPurchaseReturn_LineInput> Lines { get; set; } = new();

    // C4 final run, G-04: ADR-003 transition Draft -> Posted requires approval
    // Purpose = PurchaseReturn. A manager/owner confirms with email + PIN.
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin { get; set; } = string.Empty;

    // C4 final run, G-04: optional idempotency key from the Idempotency-Key header.
    public string? OperationKey { get; set; }
}

public class PostPurchaseReturn_LineInput
{
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public Guid? GoodsReceiptLineItemId { get; set; }
    public decimal ReturnedQuantity { get; set; }
}

public class PostPurchaseReturn_Response
{
    public Guid PurchaseReturnId { get; set; }
    public string ReturnNumber { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public decimal TotalQuantity { get; set; }
    public decimal TotalCostValue { get; set; }
    public List<PostPurchaseReturn_LineResult> Lines { get; set; } = new();
    public bool IsReplay { get; set; }
}

public class PostPurchaseReturn_LineResult
{
    public int LineNumber { get; set; }
    public decimal ReturnedQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal CostValue { get; set; }
    public bool IsEstimated { get; set; }
    public string? EstimatedReason { get; set; }
}