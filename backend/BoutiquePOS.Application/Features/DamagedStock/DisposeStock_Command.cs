using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.DamagedStock;

/// <summary>
/// Stock disposition transitions per ADR 003 section 15.
/// Allowed (from, to) pairs:
///   Sellable     -> Damaged       (no approval; consequence of a discovered defect)
///   Sellable     -> Quarantined   (requires approval: DamagedStockWriteOff)
///   Damaged      -> WrittenOff    (requires approval: DamagedStockWriteOff)
///   Quarantined  -> WrittenOff    (requires approval: DamagedStockWriteOff)
///   Damaged      -> Sellable      (requires approval: DamagedStockReinstatement)
///   Quarantined  -> Sellable      (requires approval: DamagedStockReinstatement)
/// WrittenOff is terminal. WrittenOff -> anything is rejected.
/// </summary>
public class DisposeStock_Command : IRequest<Result<DisposeStock_Response>>
{
    public Guid ProductVariantId { get; set; }
    public decimal Quantity { get; set; }
    public StockDisposition From { get; set; }
    public StockDisposition To { get; set; }
    public Guid? ApprovalTokenId { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public enum StockDisposition
{
    Sellable,
    Damaged,
    Quarantined,
    WrittenOff
}

public class DisposeStock_Response
{
    public Guid ProductVariantId { get; set; }
    public decimal SellableAfter { get; set; }
    public decimal DamagedAfter { get; set; }
    public decimal QuarantinedAfter { get; set; }
    public decimal WrittenOffAfter { get; set; }
    public decimal TotalCostValueAfter { get; set; }
}