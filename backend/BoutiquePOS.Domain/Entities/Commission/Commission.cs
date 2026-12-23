using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Commission;

// ---------------------------------------------------------------------------------------------------------------
// W5 slice 1 (NR-19, ADM-13; check W5-01): painter commission - a mechanism only.
//
// DEC-08 (who is a painter, basis, eligible items, earned event, return and payout rule) is NOT approved. So:
//   - there is no commission rule until the owner sets one; with no rule nothing is earned;
//   - a rule is a new version that starts when it is saved (never back-dated, so old bills are not re-priced);
//   - commission is earned only from a posted, not voided bill linked to a painter, at the rule in force at the
//     bill's time; a posted return of that bill takes back its share at the same rule; a void takes back the rest;
//   - payout is a manual record only (cash from the payer's open shift, or UPI/bank with a reference), never more
//     than the painter's balance, once per operation ID. No automated payout.
// Every money row is a CommissionEntry (signed); the balance is their sum. Rows are never changed.
// ---------------------------------------------------------------------------------------------------------------

public class Painter : TenantAwareEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Mobile { get; set; }
    public string? Note { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid CreatedByUserId { get; set; }
}

/// <summary>The painter who brought a bill. One per bill; set once.</summary>
public class PainterSaleLink : TenantAwareEntity
{
    public Guid SaleId { get; set; }
    public Guid PainterId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public Guid LinkedByUserId { get; set; }
    public DateTime LinkedAt { get; set; }
}

public enum CommissionBasis
{
    Stopped = 0,        // no commission from this version on
    TaxableValue = 1,   // percent of the bill's taxable value (before GST)
    BillTotal = 2,      // percent of the bill's grand total (with GST)
}

/// <summary>A version of the commission rule. Starts when saved; old versions are kept.</summary>
public class CommissionRule : TenantAwareEntity
{
    public int Version { get; set; }
    public CommissionBasis Basis { get; set; }
    public decimal RatePercent { get; set; }
    public DateTime EffectiveFrom { get; set; }
    public string? Note { get; set; }
    public Guid SetByUserId { get; set; }
}

public enum CommissionEntryKind
{
    Earned = 1,            // + from a posted bill
    ReturnAdjustment = 2,  // - from a posted return of that bill
    VoidAdjustment = 3,    // - the rest, when the bill is voided
    Payout = 4,            // - a manual payout
}

public class CommissionEntry : TenantAwareEntity
{
    public Guid PainterId { get; set; }
    public CommissionEntryKind Kind { get; set; }
    public Guid? SaleId { get; set; }
    public Guid? SaleReturnId { get; set; }
    public Guid? PayoutId { get; set; }
    public Guid? RuleId { get; set; }
    public int? RuleVersion { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal Amount { get; set; }          // signed: earned +, adjustments and payouts -
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public DateTime OccurredAt { get; set; }     // time of the bill, return, void or payout
}

public class CommissionPayout : TenantAwareEntity
{
    public Guid PainterId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public Guid? ShiftId { get; set; }
    public Guid? CashMovementId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public Guid PaidByUserId { get; set; }
    public DateTime PaidAt { get; set; }
}
