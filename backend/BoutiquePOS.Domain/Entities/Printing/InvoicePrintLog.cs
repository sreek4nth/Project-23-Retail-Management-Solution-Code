using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Printing;

public class InvoicePrintLog : TenantAwareEntity
{
    public Guid     InvoiceId       { get; set; }
    public Guid     PrintedByUserId { get; set; }
    public DateTime PrintedAt       { get; set; } = DateTime.UtcNow;
    public string   PrintType       { get; set; } = "Original";
    public string   ReceiptFormat   { get; set; } = "Thermal";
    // W5 slice 3 (W5-03): 1 = the original, 2 = the first reprint, ... (empty for prints made before W5-3).
    public int?     CopyNumber      { get; set; }
    // W5 slice 3: why a copy was printed again (asked for when the owner's setting requires it).
    public string?  Reason          { get; set; }
    public Guid?    ShopId          { get; set; }
    public Guid?    CounterId       { get; set; }
}