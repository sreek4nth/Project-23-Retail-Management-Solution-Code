using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Entities.Inventory;

namespace BoutiquePOS.Domain.Entities.Supplier;

/// <summary>
/// Phase 8 — Supplier master record.
/// Aggregate root for supplier contact and classification data.
/// One supplier belongs to exactly one tenant.
/// </summary>
public class Supplier : TenantAwareEntity
{
    /// <summary>Human-readable code auto-generated at creation (e.g. SUP-001). Unique per tenant.</summary>
    public string SupplierCode { get; set; } = string.Empty;

    /// <summary>Trading name of the supplier. Required.</summary>
    public string Name { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public bool IsPreferred { get; set; } = false;

    public SupplierType SupplierType { get; set; } = SupplierType.General;

    /// <summary>Free-text operational notes or classification remarks.</summary>
    public string? Remarks { get; set; }

    // W3 slice 4 (NR-17): purchase terms as agreed with this supplier (empty = not recorded).
    // They are copied onto each bill when it posts, so later changes do not alter old bills.
    public int? CreditDays { get; set; }
    public decimal? CashDiscountPercent { get; set; }
    public int? CashDiscountDays { get; set; }

    public Guid CreatedByUserId { get; set; }
    public Guid? UpdatedByUserId { get; set; }

    // Navigation
    public SupplierContact Contact { get; set; } = null!;
    public ICollection<StockEntry> StockEntries { get; set; } = new List<StockEntry>();
}