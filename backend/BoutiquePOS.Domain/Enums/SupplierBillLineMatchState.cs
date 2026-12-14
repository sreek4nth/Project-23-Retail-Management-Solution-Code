namespace BoutiquePOS.Domain.Enums;

public enum SupplierBillLineMatchState
{
    Unmatched,
    MatchPending,
    Matched,
    DiscrepancyPendingApproval,
    DiscrepancyApproved,
    DiscrepancyRejected
}
