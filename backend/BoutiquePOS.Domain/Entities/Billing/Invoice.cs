using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Billing;

/// <summary>
/// The generated invoice record for a completed Sale. Created together with
/// Sale, SaleItem, and Payment in CompleteSale_Handler's single atomic save.
/// </summary>
public class Invoice : TenantAwareEntity
{
    public Guid SaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateOnly InvoiceDate { get; set; }
    public decimal GrandTotal { get; set; } // snapshot

    // C1 (ADR-005, proposed): set when the invoice is posted. Null means the invoice predates
    // snapshots. When set, null customer fields mean a walk-in sale (no customer profile).
    public DateTime? SnapshotCapturedAt { get; set; }
    public string? CustomerNameSnapshot { get; set; }
    public string? CustomerMobileSnapshot { get; set; }
    public string? CustomerAddressSnapshot { get; set; }

    public GstType? GstTypeSnapshot { get; set; }
    public string? SupplierGstinSnapshot { get; set; }
    public string? LegalBusinessNameSnapshot { get; set; }

    public Sale Sale { get; set; } = null!;
}