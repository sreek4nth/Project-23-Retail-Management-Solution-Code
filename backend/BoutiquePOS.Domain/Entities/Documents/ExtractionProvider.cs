using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Documents;

// W3 slice 9 (NR-13, NR-22; DOC-07..11, DOC-16, DOC-17; ENG-11; OPS-10; check W3-06): the OPTIONAL outside
// reading provider (for example an AI service). Default OFF. No real provider is installed in this build;
// only adapters that the server registers AND allows in its configuration can be chosen, and enabling
// needs a successful connection test with exactly the saved adapter, model and credential reference.
// The credential itself is never stored here: only a reference to a server secret (for example env:NAME).
public class ExtractionProviderSetting : TenantAwareEntity
{
    public bool IsEnabled { get; set; }
    public string? AdapterCode { get; set; }
    public string? Model { get; set; }
    public string? CredentialReference { get; set; }   // "env:NAME" - never the secret itself
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxFileMb { get; set; } = 5;
    public int MaxPages { get; set; } = 5;
    public int MonthlyCallLimit { get; set; }           // 0 = no calls allowed
    public decimal MonthlyCostLimit { get; set; }       // estimated, INR; 0 = no cost allowed
    public decimal EstimatedCostPerCall { get; set; }   // the estimate basis, INR per document
    public string AllowedSupplierIdsJson { get; set; } = "[]";   // scope: empty = every supplier
    public int Version { get; set; } = 1;
    public DateTime? LastProbeOkAt { get; set; }
    public string? LastProbeFingerprint { get; set; }   // adapter|model|credential reference that passed the test
    public Guid UpdatedByUserId { get; set; }
}

// Every provider call or refusal: kind, outcome, duration, measured units and estimated cost. The error
// text is redacted (no credential, no document content).
public class ExtractionProviderUsage : TenantAwareEntity
{
    public Guid? SupplierDocumentId { get; set; }
    public string AdapterCode { get; set; } = string.Empty;
    public string? Model { get; set; }
    public string Kind { get; set; } = "Extract";        // Probe | Extract
    public string Outcome { get; set; } = "Failed";      // Succeeded | Failed | Refused
    public int DurationMs { get; set; }
    public int InputUnits { get; set; }
    public int OutputUnits { get; set; }
    public decimal EstimatedCost { get; set; }
    public bool IsTestDouble { get; set; }
    public string? Error { get; set; }
    public Guid UserId { get; set; }
    public DateTime OccurredAt { get; set; }
}
