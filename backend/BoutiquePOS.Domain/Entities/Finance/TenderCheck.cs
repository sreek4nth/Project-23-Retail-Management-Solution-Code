using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities.Finance;

/// <summary>
/// W4 slice 5 (CTL-06, ENG-15, OPS-07; check W4-05): an owner's or manager's check of one UPI or card payment
/// against the bank or provider statement.
///
/// A UPI or card amount recorded on a bill or a collection is only the cashier's record: it is NOT a provider
/// verification. Until someone checks it, it is "Recorded". A check marks it Matched (with the statement or
/// settlement reference) or Exception (with a note: missing, wrong amount, ...). A later check is a new row that
/// supersedes the previous one, so the whole history stays. Nothing here talks to a bank or provider.
///
/// SourceType: "SaleTender" (a payment split of a sale) or "Collection" (a customer collection).
/// </summary>
public class TenderCheck : TenantAwareEntity
{
    public string SourceType { get; set; } = string.Empty;
    public Guid SourceId { get; set; }
    public Guid? ShopId { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public decimal Amount { get; set; }

    public TenderCheckState State { get; set; }
    public string? SettlementReference { get; set; }
    public string? Note { get; set; }

    public Guid CheckedByUserId { get; set; }
    public DateTime CheckedAt { get; set; }
    public Guid? SupersedesCheckId { get; set; }
    public bool IsCurrent { get; set; } = true;
}

public enum TenderCheckState
{
    Matched = 1,
    Exception = 2,
}
