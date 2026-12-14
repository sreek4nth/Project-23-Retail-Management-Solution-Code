using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Supplier;

/// <summary>
/// Phase 8 — Stores all contact, address and payment details for a supplier.
/// Always created alongside the parent Supplier. Updated through the supplier aggregate.
/// </summary>
public class SupplierContact : BaseEntity
{
    public Guid SupplierId { get; set; }

    public string? ContactPersonName { get; set; }

    /// <summary>Primary contact phone number.</summary>
    public string? Phone { get; set; }

    public string? Email { get; set; }

    /// <summary>
    /// Supplier's GST Identification Number.
    /// Optional. When provided, validated as 15-character alphanumeric.
    /// </summary>
    public string? Gstin { get; set; }

    public string? AddressLine1 { get; set; }

    public string? City { get; set; }

    public string? State { get; set; }

    public string? Pincode { get; set; }

    public PaymentTerms? PaymentTerms { get; set; }

    // Navigation
    public Supplier Supplier { get; set; } = null!;
}