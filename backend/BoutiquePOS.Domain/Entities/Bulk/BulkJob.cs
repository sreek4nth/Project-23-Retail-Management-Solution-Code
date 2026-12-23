using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Bulk;

/// <summary>
/// W5 slice 4 (W5-04; NR-24): the receipt of one bulk job (catalog import or export): who ran it, when, how long it
/// took, the counts, and for an import the rows that were not imported with the reason (the rejection log).
/// A job is written once when it finishes; it is never changed afterwards.
/// </summary>
public class BulkJob : TenantAwareEntity
{
    public string Kind { get; set; } = string.Empty;          // CatalogImport | CatalogExport
    public string Status { get; set; } = string.Empty;        // Completed | Failed
    public Guid RequestedByUserId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime FinishedAt { get; set; }
    public int DurationMs { get; set; }
    public int TotalRows { get; set; }
    public int ImportedRows { get; set; }
    public int AlreadyImportedRows { get; set; }
    public int ConflictRows { get; set; }
    public int RejectedRows { get; set; }
    public int ExportedRows { get; set; }
    public Guid? PreviewBatchId { get; set; }
    public string? FileName { get; set; }
    public string? OperationKey { get; set; }
    public string ScopeLabel { get; set; } = string.Empty;
    public string? Error { get; set; }
    /// <summary>JSON list of { rowNumber, sku, productCode, reason } (at most the import's row limit).</summary>
    public string RejectionsJson { get; set; } = "[]";
}
