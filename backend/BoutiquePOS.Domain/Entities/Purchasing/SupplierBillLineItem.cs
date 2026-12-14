using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Purchasing;

public class SupplierBillLineItem : TenantAwareEntity
{
    public Guid SupplierBillId { get; set; }
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public decimal BilledQuantity { get; set; }
    public decimal BilledUnitCost { get; set; }
    public decimal LineSubTotal { get; set; }
    public decimal LineTaxRate { get; set; }
    public decimal LineTaxAmount { get; set; }
    public decimal LineTotal { get; set; }

    public Guid? MatchedGoodsReceiptLineItemId { get; set; }
    public SupplierBillLineMatchState MatchState { get; set; } = SupplierBillLineMatchState.Unmatched;
    public decimal? MatchedQuantity { get; set; }
    public decimal? MatchedUnitCost { get; set; }
    public decimal? VarianceQuantity { get; set; }
    public decimal? VarianceUnitCost { get; set; }
    public Guid? DiscrepancyApprovalTokenId { get; set; }
    public DateTime? MatchResolvedAt { get; set; }
    public Guid? MatchResolvedByUserId { get; set; }

    public SupplierBill SupplierBill { get; set; } = null!;
    public GoodsReceiptLineItem? MatchedGoodsReceiptLineItem { get; set; }
}
