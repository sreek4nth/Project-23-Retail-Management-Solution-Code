namespace BoutiquePOS.Application.Features.SupplierBills;

public class PostSupplierBill_Response
{
    public Guid SupplierBillId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public decimal GrandTotal { get; set; }
    public string? CostingStatus { get; set; }   // W3 slice 3
    public List<PostSupplierBill_LineResult> Lines { get; set; } = new();
    public bool IsReplay { get; set; }   // W3 slice 2
}

public class PostSupplierBill_LineResult
{
    public Guid SupplierBillLineItemId { get; set; }
    public int LineNumber { get; set; }
    public string MatchState { get; set; } = string.Empty;
    public decimal? MatchedQuantity { get; set; }
    public decimal? MatchedUnitCost { get; set; }
    public decimal? VarianceQuantity { get; set; }
    public decimal? VarianceUnitCost { get; set; }
}