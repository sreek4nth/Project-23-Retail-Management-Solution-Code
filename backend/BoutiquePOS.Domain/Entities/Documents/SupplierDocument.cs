using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Documents;

// W3 slice 5 (NR-13, NR-24; DOC-11..15, DOC-18, OPS-09; check W3-03): a supplier invoice file taken in
// for review. Taking it in, reading it and editing the draft never create stock or money. Only an
// approved, unchanged draft version can be posted, through the normal direct-purchase posting.
//   Received -> ReviewRequired -> Approved -> Posted, or Rejected. Editing an approved draft sends it
//   back to ReviewRequired (the approval is for one exact draft version).
public enum SupplierDocumentStatus
{
    Received,
    ReviewRequired,
    Approved,
    Posted,
    Rejected,
}

public class SupplierDocument : TenantAwareEntity
{
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int? PageCount { get; set; }
    /// <summary>SHA-256 of the file bytes (hex). The same file twice is a duplicate of the first.</summary>
    public string Sha256 { get; set; } = string.Empty;
    public SupplierDocumentStatus Status { get; set; } = SupplierDocumentStatus.Received;
    /// <summary>How the draft was filled: Manual (W3 slice 5), Template (PDF text) or Ocr (scan) later.</summary>
    public string ExtractionMethod { get; set; } = "Manual";
    /// <summary>The draft (JSON). Holds no money or stock effect.</summary>
    public string DraftJson { get; set; } = "{}";
    public int DraftVersion { get; set; } = 1;
    public int? ApprovedVersion { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public Guid? PostedPurchaseOrderId { get; set; }
    public Guid? PostedSupplierBillId { get; set; }
    public DateTime? PostedAt { get; set; }
    public string? RejectedReason { get; set; }
    public Guid UploadedByUserId { get; set; }
    // W3 slice 6: text read from the PDF's text layer (bounded), and the template version that read it.
    public string? ExtractedText { get; set; }
    public Guid? TemplateId { get; set; }
    public int? TemplateVersion { get; set; }
    // W3 slice 7: where the text came from (PdfText | Ocr) and the OCR words it was not sure of (JSON list).
    public string? TextSource { get; set; }
    public string? LowConfidenceWords { get; set; }
}

public class SupplierDocumentFile : TenantAwareEntity
{
    public Guid SupplierDocumentId { get; set; }
    public byte[] Content { get; set; } = Array.Empty<byte>();
}

// Processing log (OPS-09, DOC-15): what happened to a document, when, how long it took and the safe
// (redacted) outcome. Never holds the file content or extracted amounts.
public class SupplierDocumentEvent : TenantAwareEntity
{
    public Guid SupplierDocumentId { get; set; }
    public string Event { get; set; } = string.Empty;
    public string? Message { get; set; }
    public int? DurationMs { get; set; }
    public int? DraftVersion { get; set; }
    public Guid? UserId { get; set; }
    public DateTime OccurredAt { get; set; }
}
