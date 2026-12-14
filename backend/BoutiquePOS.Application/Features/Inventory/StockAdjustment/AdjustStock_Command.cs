using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Inventory.StockAdjustment;

public class AdjustStock_Command : IRequest<Result<AdjustStock_Response>>
{
    public Guid ProductVariantId { get; set; }
    public AdjustmentType AdjustmentType { get; set; }

    /// <summary>
    /// Signed quantity change.
    /// Negative for reductions (Damage, Loss, Theft).
    /// Positive for additions (FoundStock, Correction).
    /// Cannot be zero.
    /// </summary>
    public int QuantityChange { get; set; }

    /// <summary>
    /// C4 costing: unit cost for positive (additive) adjustments. If null,
    /// the handler falls back to ProductVariant.CostPrice. Ignored for
    /// negative adjustments, which use the current InventoryStock.AverageCost
    /// as the cost basis (what the lost/damaged stock was worth).
    /// </summary>
    public decimal? UnitCost { get; set; }

    public string Reason { get; set; } = string.Empty;
}
