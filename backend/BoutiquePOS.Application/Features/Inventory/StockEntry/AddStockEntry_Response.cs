namespace BoutiquePOS.Application.Features.Inventory.StockEntry;

public class AddStockEntry_Response
{
    public Guid StockEntryId { get; set; }
    public Guid ProductVariantId { get; set; }
    public int Quantity { get; set; }
    public decimal CostPrice { get; set; }
    public string? ReferenceNumber { get; set; }
    public DateOnly EntryDate { get; set; }
    public int UpdatedQuantityOnHand { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsReplay { get; set; }   // W6-0a: true when a retry returned the first entry
}
