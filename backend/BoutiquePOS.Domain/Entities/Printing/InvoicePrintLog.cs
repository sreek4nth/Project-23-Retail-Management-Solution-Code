using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Printing;

public class InvoicePrintLog : TenantAwareEntity
{
    public Guid     InvoiceId       { get; set; }
    public Guid     PrintedByUserId { get; set; }
    public DateTime PrintedAt       { get; set; } = DateTime.UtcNow;
    public string   PrintType       { get; set; } = "Original";
    public string   ReceiptFormat   { get; set; } = "Thermal";
}