using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Integrations;

// A sales order imported from an external channel for visibility/reconciliation only.
// This is intentionally NOT a Sale/SaleItem — POS sales data must never be touched
// by an integration import (Phase 10 validation requirement).
public class ExternalOrder : TenantAwareEntity
{
    public Guid IntegrationProviderId { get; set; }
    public IntegrationProvider? IntegrationProvider { get; set; }

    public string ExternalOrderId { get; set; } = string.Empty;
    public string ExternalOrderNumber { get; set; } = string.Empty;

    public DateTime OrderedAt { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }

    public decimal TotalAmount { get; set; }
    public string Currency { get; set; } = "INR";

    public ExternalOrderImportStatus ImportStatus { get; set; } = ExternalOrderImportStatus.Imported;

    // Razorpay (or other gateway) payment reference captured off the imported order payload —
    // reference only, no checkout/settlement flow is implemented in Phase 10.
    public string? PaymentReference { get; set; }

    // Full raw payload snapshot for audit/debugging without needing to re-fetch from the provider.
    public string RawPayloadSnapshot { get; set; } = string.Empty;

    public ICollection<ExternalOrderItem> Items { get; set; } = new List<ExternalOrderItem>();
}
