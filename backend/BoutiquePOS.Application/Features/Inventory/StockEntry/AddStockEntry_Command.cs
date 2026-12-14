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
}