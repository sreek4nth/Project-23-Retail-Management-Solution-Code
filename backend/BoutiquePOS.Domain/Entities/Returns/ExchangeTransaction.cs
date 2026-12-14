using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Catalog;

namespace BoutiquePOS.Domain.Entities.Returns;

/// <summary>
/// Records the replacement item issued during an exchange.
/// Always paired with a SaleReturn (the original item return side of the exchange).
/// Phase 5. C4 ADR 007: for exchanges processed under the rewritten model, this
/// becomes a link row — ReplacementSaleId/ExchangeCreditApplied drive the figures;
/// ReplacementProductVariantId/ReplacementQuantity/ReplacementUnitPrice/
/// DifferenceAmount are kept for history but no longer drive any report. Legacy
/// (pre-ADR 007) rows have ReplacementSaleId = null and are labelled "legacy
/// exchange" in return detail.
/// </summary>
public class ExchangeTransaction : TenantAwareEntity
{
    public Guid SaleReturnId { get; set; }

    /// <summary>The variant the customer is receiving as replacement.</summary>
    public Guid ReplacementProductVariantId { get; set; }

    /// <summary>C4 ADR 007 Section 4: int -> decimal so fractional quantities
    /// (e.g. metres of fabric) are not truncated (fixes defect X6).</summary>
    public decimal ReplacementQuantity { get; set; }

    /// <summary>Snapshot of the replacement variant's current SellingPrice at exchange time.</summary>
    public decimal ReplacementUnitPrice { get; set; }

    /// <summary>
    /// Net difference: ReplacementValue − ReturnedValue.
    /// Positive = customer owes the store more.
    /// Negative = store owes the customer a refund.
    /// Zero = even exchange.
    /// Legacy field — kept for history. Under ADR 007 the real figures come from
    /// the return leg (SaleReturn) and the sale leg (ReplacementSale) directly.
    /// </summary>
    public decimal DifferenceAmount { get; set; }

    public Guid ProcessedByUserId { get; set; }

    /// <summary>
    /// C4 ADR 007 — the posted Sale for the replacement item(s), created via
    /// SalePostingService in the same transaction as the return. Null for legacy
    /// (pre-ADR 007) exchange rows.
    /// </summary>
    public Guid? ReplacementSaleId { get; set; }

    /// <summary>
    /// C4 ADR 007 Section 4 invariant: ExchangeCreditApplied = SUM(ExchangeCredit
    /// refund rows for the return) = ExchangeCredit split amount on ReplacementSale.
    /// = min(return value R, replacement sale grand total G). Null for legacy rows.
    /// </summary>
    public decimal? ExchangeCreditApplied { get; set; }

    // Navigation
    public SaleReturn SaleReturn { get; set; } = null!;
    public ProductVariant ReplacementProductVariant { get; set; } = null!;
    public Sale? ReplacementSale { get; set; }
}
