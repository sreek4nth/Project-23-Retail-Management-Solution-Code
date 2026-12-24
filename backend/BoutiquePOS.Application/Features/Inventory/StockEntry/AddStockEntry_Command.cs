using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Inventory.StockEntry;

public class AddStockEntry_Command : IRequest<Result<AddStockEntry_Response>>
{
    public Guid ProductVariantId { get; set; }
    public int Quantity { get; set; }
    public decimal CostPrice { get; set; }
    public string? ReferenceNumber { get; set; }
    public DateOnly EntryDate { get; set; }
    public string? Notes { get; set; }

    /// <summary>
    /// Phase 8 — optional supplier linkage.
    /// When provided, the stock entry will appear in the supplier's purchase history.
    /// Supplier must belong to the same tenant. Does not create a purchase order.
    /// </summary>
    public Guid? SupplierId { get; set; }

    /// <summary>
    /// W1 slice 6c: optional unit (a unit set on the item). When given, EnteredQuantity is in that unit,
    /// the server converts it exactly to Quantity (base unit) and Quantity sent by the client is ignored.
    /// Cost price stays per base unit.
    /// </summary>
    public Guid? UnitId { get; set; }
    public decimal? EnteredQuantity { get; set; }

    /// <summary>
    /// W6-0a (GAP-W6-003, cross-track F-01 class): from the Idempotency-Key header; required. A retry with the same
    /// key and the same request returns the first entry and adds no stock; the same key with another request is refused.
    /// </summary>
    public string? OperationKey { get; set; }
}