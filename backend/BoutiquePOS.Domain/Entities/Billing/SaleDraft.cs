using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Billing;

public class SaleDraft : TenantAwareEntity
{
    public Guid CashierUserId { get; set; }
    public Guid? CustomerId { get; set; }
    public string DraftPayloadJson { get; set; } = string.Empty;
    public DateTime LastModifiedAt { get; set; } = DateTime.UtcNow;
    public string? ReferenceNote { get; set; }

    // C2 item 2: revision tracking + posted-draft prevention
    public int Revision { get; set; } = 1;
    public Guid? SaleId { get; set; }
    public DateTime? PostedAt { get; set; }
}