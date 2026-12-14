namespace BoutiquePOS.Application.Features.Reconciliation.Daily;

/// <summary>
/// C4 Phase E - reconciliation reads (ADR 005 4.7). CloseShift calls
/// ComputeExpectedCashAsync to derive the shift's expected drawer before
/// comparing to counted cash. GetDailyReconciliationAsync computes the full
/// 27 line daily reconciliation across all cash and ledger operations.
/// </summary>
public interface IDailyReconciliationService
{
    /// <summary>
    /// Expected cash for a shift, per ADR 005 D8:
    ///   OpeningFloat
    ///   + cash sale tenders (that cashier, shift business dates)
    ///   - cash refunds (that cashier, shift business dates)
    ///   + cash collections of old dues (that cashier, shift business dates)
    ///   - cash supplier payments (that cashier, shift business dates)
    ///   + manual PaidIn - manual PaidOut for the shift
    /// </summary>
    Task<decimal> ComputeExpectedCashAsync(Guid shiftId, CancellationToken cancellationToken);

    /// <summary>
    /// Full daily reconciliation for a business date and store across 27 lines (ADR 005 4.7; 5 return/net lines added by the C4 P0-1 correction; 2 void lines added by C4 P0-5).
    /// </summary>
    Task<DailyReconciliationReport> GetDailyReconciliationAsync(DateOnly businessDate, Guid storeId, CancellationToken cancellationToken);
}
