using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Features.Inventory.GetInventoryLedger;

public class GetInventoryLedger_Response
{
    public Guid LedgerId { get; set; }
    public Guid ProductVariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public MovementType MovementType { get; set; }
    public Guid ReferenceId { get; set; }
    public decimal QuantityBefore { get; set; }
    public decimal QuantityChange { get; set; }
    public decimal QuantityAfter { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
}
