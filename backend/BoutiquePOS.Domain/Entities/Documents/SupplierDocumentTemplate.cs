using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Documents;

// W3 slice 6 (NR-13; DOC-12, DOC-16, DOC-17; check W3-03): how one supplier's PDF bills are read.
// A template is never changed in place: saving makes a new version (same FamilyId, Version + 1) and the
// old one stays, so every document shows exactly which version read it. Reading only fills a draft;
// a person still checks and approves it before anything is posted.
public class SupplierDocumentTemplate : TenantAwareEntity
{
    public Guid FamilyId { get; set; }
    public int Version { get; set; } = 1;
    public bool IsCurrent { get; set; } = true;     // the newest version of the family
    public bool IsActive { get; set; } = true;      // inactive templates are not used to read new files
    public Guid SupplierId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string RulesJson { get; set; } = "{}";
    public Guid CreatedByUserId { get; set; }
}

// W3 slice 6 (DOC-13): "this text on this supplier's bill is this item of ours". Added by hand or learned
// when a person approves a draft. Never guessed: an item text with no alias stays unmatched for review.
public class SupplierItemAlias : TenantAwareEntity
{
    public Guid SupplierId { get; set; }
    public string SupplierItemText { get; set; } = string.Empty;   // normalised: upper case, single spaces
    public Guid ProductVariantId { get; set; }
    public string Source { get; set; } = "Manual";                 // Manual | Learned
    public Guid CreatedByUserId { get; set; }
}
