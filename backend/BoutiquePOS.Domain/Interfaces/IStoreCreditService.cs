namespace BoutiquePOS.Domain.Interfaces;

/// <summary>
/// C4 Phase D - store-credit service. All store-credit writes go through this
/// service so the account-lock + ledger pattern is enforced in one place.
/// Issue: refund-by-store-credit. Redeem: sale paid in store credit.
/// Both operations acquire the StoreCreditAccount FOR UPDATE lock, check
/// balance (for redeem), write a StoreCreditLedger row, and update CurrentBalance
/// in the same transaction as the caller's SaveChanges.
/// See C4 ADR 004 D5, D6, Section 6.3.
/// </summary>
public interface IStoreCreditService
{
    /// <summary>
    /// Issues store credit (positive amount to ledger, current balance up).
    /// Creates the customer's StoreCreditAccount if it does not exist.
    /// Caller must SaveChanges after; the account row is locked but not committed
    /// until the outer transaction or unit of work saves.
    /// </summary>
    Task IssueAsync(
        Guid tenantId,
        Guid customerId,
        decimal amount,
        string referenceType,
        Guid? referenceId,
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Redeems store credit (negative amount to ledger, current balance down).
    /// Throws InvalidOperationException if CurrentBalance is insufficient.
    /// Creates the account if absent (with zero balance, so redeem fails).
    /// </summary>
    Task RedeemAsync(
        Guid tenantId,
        Guid customerId,
        decimal amount,
        string referenceType,
        Guid? referenceId,
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Read-only: current balance from StoreCreditLedger SUM, authoritative.
    /// Does not lock. For write paths, use the internal current-balance check
    /// inside Issue/Redeem instead.
    /// </summary>
    Task<decimal> GetBalanceAsync(
        Guid tenantId,
        Guid customerId,
        CancellationToken cancellationToken = default);
}