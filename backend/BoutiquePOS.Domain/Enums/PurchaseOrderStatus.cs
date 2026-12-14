namespace BoutiquePOS.Domain.Enums;

/// <summary>
/// Phase 9 — Purchase order lifecycle.
/// Draft -> Submitted -> Approved -> (received; auto Closed once fully received)
/// Draft / Submitted / Approved -> Cancelled (only before any goods receipt exists)
/// </summary>
public enum PurchaseOrderStatus
{
    Draft,
    Submitted,
    Approved,
    Cancelled,
    Closed
}
