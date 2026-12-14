using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Customer;

/// <summary>
/// C4 Phase D - append-only store-credit ledger (liability: shop owes customer).
/// Positive AmountDelta means store credit was issued (refund by store credit,
/// manual adjustment up). Negative AmountDelta means store credit was redeemed
/// (sale paid partly or wholly in store credit, manual adjustment down).
/// BalanceAfter is a per-row snapshot; the authoritative balance is
/// SUM(AmountDelta). StoreCreditAccount.CurrentBalance is the locked cached header.
/// ExpiresAt is reserved for Phase E expiry logic and is not read in Phase D.
/// See C4 ADR 004 D1, D5, D6, D12.
/// </summary>
public class StoreCreditLedger : TenantAwareEntity
{
    public Guid CustomerId { get; set; }
    public decimal AmountDelta { get; set; }
    public decimal BalanceAfter { get; set; }
    public string ReferenceType { get; set; } = string.Empty;
    public Guid? ReferenceId { get; set; }
    public DateTime PostedAt { get; set; } = DateTime.UtcNow;
    public Guid CreatedByUserId { get; set; }
    public string? Notes { get; set; }

    /// <summary>
    /// Reserved for Phase E expiry logic. NULL means never expires.
    /// Nothing in Phase D reads or writes this field.
    /// </summary>
    public DateTime? ExpiresAt { get; set; }

    public BoutiquePOS.Domain.Entities.Customer.Customer Customer { get; set; } = null!;
}