using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Estimates;

// W2 slice 6a (NR-08, NR-09): a priced quotation. No stock, tax or money effect.
// Draft = editable. PartlyConverted / Converted = some / all lines became invoice lines (W2-6b).
// Cancelled = closed without conversion. A clone is a new Draft that keeps a link to its origin;
// the origin is never changed by cloning or by edits to the clone.
public enum EstimateStatus
{
    Draft = 0,
    PartlyConverted = 1,
    Converted = 2,
    Cancelled = 3,
}

public class Estimate : TenantAwareEntity
{
    public string EstimateNumber { get; set; } = string.Empty;   // EST/26-27/0001
    public EstimateStatus Status { get; set; } = EstimateStatus.Draft;

    // Shop the estimate was made for (null when the group has no shops).
    public Guid? ShopId { get; set; }

    // Clone lineage: the estimate this one was copied from, and its number at copy time.
    public Guid? OriginEstimateId { get; set; }
    public string? OriginEstimateNumber { get; set; }

    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? Notes { get; set; }

    public Guid CreatedByUserId { get; set; }

    // Totals as priced by the server at the last save (tax-inclusive lines included).
    public decimal SubTotal { get; set; }
    public decimal TaxableTotal { get; set; }
    public decimal GstTotal { get; set; }
    public decimal GrandTotal { get; set; }

    // Expected version: every save adds 1; an edit based on an older version is refused.
    public int Version { get; set; } = 1;

    public ICollection<EstimateLine> Lines { get; set; } = new List<EstimateLine>();
}
