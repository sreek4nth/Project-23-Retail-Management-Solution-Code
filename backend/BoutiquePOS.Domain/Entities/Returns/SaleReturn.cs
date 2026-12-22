using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Returns;

/// <summary>
/// Header record for a post-sale return transaction.
/// Always linked to a completed Sale — never modifies the original Sale or SaleItem records.
/// One SaleReturn can contain multiple SaleReturnItems (partial or full return).
/// Phase 5.
/// </summary>
public class SaleReturn : TenantAwareEntity
{
    /// <summary>The completed sale being returned against. Immutable after creation.</summary>
    public Guid OriginalSaleId { get; set; }

    public DateTime ReturnDate { get; set; } = DateTime.UtcNow;

    public string ReturnReason { get; set; } = string.Empty;

    public ReturnStatus Status { get; set; } = ReturnStatus.Pending;

    /// <summary>
    /// Total refundable amount = SUM of SaleReturnItem.LineTotal. From the C4 P0-1
    /// correction onward each LineTotal is the allocated share of the original posted
    /// sale line (taxable + GST, after discounts). Rows created before the correction
    /// hold returnQty x unitPrice and are retained unchanged (no historic rewrite).
    /// </summary>
    public decimal TotalRefundableAmount { get; set; }

    public Guid ProcessedByUserId { get; set; }

    // W2 slice 2a (GAP-W1-021): shop and counter where the return was taken (from the
    // processing user's open shift). Null on returns made before shops were used.
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }

    // W4 slice 7 (NR-10, NR-14): where the returned goods are put back, when it is not the shop of the return
    // (for example the shop that delivered them), and the cross-shop delivery the return belongs to. Null = as before.
    public BoutiquePOS.Domain.Entities.Inventory.StockLocationKind? ReturnLocationKind { get; set; }
    public Guid? ReturnLocationId { get; set; }
    public Guid? DeliveryTaskId { get; set; }

    public string? Notes { get; set; }

    // Navigation
    public Billing.Sale OriginalSale { get; set; } = null!;
    public ICollection<SaleReturnItem> Items { get; set; } = new List<SaleReturnItem>();
    /// <summary>
    /// C4 P0-3: a return can carry several refunds - one per settled RefundReservation
    /// (one reservation per returned sale line). Legacy pre-C4 returns without
    /// reservations still have at most one whole-return refund, enforced by the partial
    /// unique index on SaleReturnId WHERE RefundReservationId IS NULL.
    /// </summary>
    public ICollection<RefundTransaction> RefundTransactions { get; set; } = new List<RefundTransaction>();

    /// <summary>
    /// C4 P0-5: the consumed manager ApprovalToken (Purpose = ReturnLimitException)
    /// when a cashier's refund total exceeded the configured limit. Null otherwise.
    /// </summary>
    public Guid? ReturnApprovalTokenId { get; set; }
    public ExchangeTransaction? ExchangeTransaction { get; set; }
}
