using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Returns;

public class SaleReturnItem : TenantAwareEntity
{
    public Guid SaleReturnId { get; set; }
    public Guid OriginalSaleItemId { get; set; }
    public Guid ProductVariantId { get; set; }
    public decimal ReturnQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }

    // C4 - original-sale snapshots copied at return time (see docs/c4/C4_ADR_001_Costing_Model.md).
    // These MUST be copied from OriginalSaleItem, never re-read from current stock or taxconfig.
    // NULL for returns against pre-C4 sales; reports must label these as "unknown."
    public decimal? UnitCostSnapshot { get; set; }
    public decimal? GstRateSnapshot { get; set; }
    public decimal? GstAmountSnapshot { get; set; }
    public decimal? TaxableAmountSnapshot { get; set; }
    public bool? TaxInclusiveSnapshot { get; set; }

    // C4 Phase C - disposition of the returned item. Default Resellable preserves Phase B behavior.
    public SaleReturnDisposition Disposition { get; set; } = SaleReturnDisposition.Resellable;

    public SaleReturn SaleReturn { get; set; } = null!;
    public Billing.SaleItem OriginalSaleItem { get; set; } = null!;
}
