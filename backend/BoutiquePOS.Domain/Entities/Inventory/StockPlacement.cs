using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Inventory;

// W2 slice 8a/8b (NR-14; check W2-03): stock by place. The company stock (inventory_stocks) stays
// the authority for selling and costing; location_stocks says where that sellable stock is.
// Every sellable stock change is placed at a shop or godown (a sale / return at the shift's shop,
// other movements at the default place: the first active shop by code), and stock transfers move
// it between places. The sum over places equals the company quantity.
public enum StockLocationKind
{
    Shop,
    Godown,
}

public class LocationStock : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }
    public StockLocationKind LocationKind { get; set; }
    public Guid LocationId { get; set; }
    public Guid ShopId { get; set; }          // the shop itself, or the godown's shop (permissions)
    public decimal QuantityOnHand { get; set; }
    public DateTime LastUpdatedAt { get; set; }
}

public class LocationStockMovement : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }
    public StockLocationKind LocationKind { get; set; }
    public Guid LocationId { get; set; }
    public decimal QuantityChange { get; set; }
    public decimal QuantityAfter { get; set; }
    public string Source { get; set; } = string.Empty;   // Opening, Sale, SaleReturn, StockEntry, ..., Transfer
    public Guid? ReferenceId { get; set; }
    public Guid? InventoryLedgerId { get; set; }
    public Guid? StockTransferId { get; set; }
    public string? Note { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime OccurredAt { get; set; }
}

public class StockTransfer : TenantAwareEntity
{
    public string TransferNumber { get; set; } = string.Empty;
    public StockLocationKind FromKind { get; set; }
    public Guid FromLocationId { get; set; }
    public StockLocationKind ToKind { get; set; }
    public Guid ToLocationId { get; set; }
    public Guid FromShopId { get; set; }      // owning shops, for visibility filters
    public Guid ToShopId { get; set; }
    public string? Note { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime PostedAt { get; set; }
    public List<StockTransferLine> Lines { get; set; } = new();
}

public class StockTransferLine : TenantAwareEntity
{
    public Guid StockTransferId { get; set; }
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
}

// W2 slice 8c (NR-14, NR-15; check W2-03): a stock count at one place is submitted, then a
// manager approves or rejects it. Approval adjusts stock by (counted - quantity at the place when
// counted) with the adjustment cost rules; nothing changes before approval.
public enum StockCountStatus
{
    Submitted,
    Approved,
    Rejected,
}

public class StockCount : TenantAwareEntity
{
    public string CountNumber { get; set; } = string.Empty;
    public StockLocationKind LocationKind { get; set; }
    public Guid LocationId { get; set; }
    public Guid ShopId { get; set; }
    public StockCountStatus Status { get; set; }
    public string? Note { get; set; }
    public Guid CountedByUserId { get; set; }
    public DateTime SubmittedAt { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public List<StockCountLine> Lines { get; set; } = new();
}

public class StockCountLine : TenantAwareEntity
{
    public Guid StockCountId { get; set; }
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal SystemQuantity { get; set; }
    public decimal CountedQuantity { get; set; }
    public decimal Difference { get; set; }
}

// W2 slice 8c (NR-15): minimum stock for an item at one place (manual reorder list).
public class PlaceMinimumStock : TenantAwareEntity
{
    public Guid ProductVariantId { get; set; }
    public StockLocationKind LocationKind { get; set; }
    public Guid LocationId { get; set; }
    public Guid ShopId { get; set; }
    public decimal MinimumQuantity { get; set; }
    public Guid UpdatedByUserId { get; set; }
}
