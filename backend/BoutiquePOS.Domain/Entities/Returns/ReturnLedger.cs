using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Returns;

/// <summary>
/// Immutable audit trail entry for each product line within a return or exchange.
/// Written once; never updated or deleted.
/// Mirrors the purpose of InventoryLedger but at the return-transaction level,
/// preserving: who returned what, when, for how much, against which invoice.
/// Phase 5.
/// </summary>
public class ReturnLedger : TenantAwareEntity
{
    public Guid SaleReturnId { get; set; }

    public Guid OriginalSaleId { get; set; }

    public Guid ProductVariantId { get; set; }

    public decimal ReturnQuantity { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal LineRefundAmount { get; set; }

    public string ReturnReason { get; set; } = string.Empty;

    /// <summary>
    /// The InventoryLedger row written by this return's reversal.
    /// Provides a direct link from the return audit to the stock movement audit.
    /// </summary>
    public Guid InventoryLedgerId { get; set; }

    /// <summary>SaleReturn or Exchange — matches the MovementType written to InventoryLedger.</summary>
    public MovementType MovementType { get; set; }

    public Guid ProcessedByUserId { get; set; }

    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public SaleReturn SaleReturn { get; set; } = null!;
}
