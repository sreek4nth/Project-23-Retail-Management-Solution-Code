namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// C4 - Identifies the source document or event that created a stock cost layer.
/// OpeningBalance is used only for the one-time backfill; new layers come from
/// GoodsReceipt, PurchaseReturnReversal (when a return to supplier reverses cost),
/// or Adjustment (positive stock corrections with a cost attached).
/// </summary>
public enum CostLayerReferenceType
{
    OpeningBalance,
    GoodsReceipt,
    PurchaseReturnReversal,
    Adjustment
}
