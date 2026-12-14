using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Customer;

/// <summary>
/// C4 Phase D - links a collection to specific CustomerLedger debit rows it was
/// applied to. This is what makes explicit allocation representable (owner decision 6)
/// rather than forcing FIFO-only. Reversal marks these rows ReversedAt; they are
/// never deleted. See C4 ADR 004 D7, D8, 5b.1.
/// </summary>
public class CustomerCollectionAllocation : TenantAwareEntity
{
    public Guid CustomerCollectionId { get; set; }
    public Guid CustomerLedgerId { get; set; }
    public decimal AppliedAmount { get; set; }
    public DateTime? ReversedAt { get; set; }

    public CustomerCollection CustomerCollection { get; set; } = null!;
    public CustomerLedger CustomerLedger { get; set; } = null!;
}