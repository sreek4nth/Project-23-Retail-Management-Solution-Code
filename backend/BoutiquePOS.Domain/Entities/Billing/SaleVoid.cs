using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Billing;

/// <summary>
/// C4 P0-5 (DEC-06 #7): the auditable reversal of a whole posted sale. The sale
/// row is never edited or deleted: Sale.VoidedAt marks it, and this record holds
/// who voided it, why, under which manager approval, and what was given back.
///
/// Policy (owner decision 18 Nov 2026): a sale can be voided only while the shift
/// that took it is still open (a sale with no shift: same business day). After
/// that, mistakes are corrected with a normal return. Whole-sale only; refused
/// once any return or exchange exists against the sale.
/// </summary>
public class SaleVoid : TenantAwareEntity
{
    public Guid SaleId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime VoidedAt { get; set; }
    public Guid VoidedByUserId { get; set; }
    public Guid ApprovalTokenId { get; set; }

    /// <summary>The sale's shift; cash is paid back out of that drawer. Null for a no-shift (non-cash) sale.</summary>
    public Guid? ShiftId { get; set; }

    /// <summary>Sale.GrandTotal at void time.</summary>
    public decimal GrandTotal { get; set; }
    /// <summary>Cash handed back (sum of the sale's cash splits).</summary>
    public decimal CashReturned { get; set; }
    /// <summary>UPI/card tenders to be reversed outside the till (sum of those splits).</summary>
    public decimal NonCashReturned { get; set; }
    /// <summary>Credit-sale portion reversed on the customer ledger.</summary>
    public decimal CreditReversed { get; set; }
    /// <summary>Store credit re-issued (the sale's store-credit redemption).</summary>
    public decimal StoreCreditReissued { get; set; }

    public Sale Sale { get; set; } = null!;
}
