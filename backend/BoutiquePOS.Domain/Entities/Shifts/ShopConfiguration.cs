using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Shifts;

/// <summary>
/// C4 Phase E: per-tenant shop configuration that drives Phase E behaviour
/// (ADR 005 D5, D9). One row per tenant. Fields with defaults are lazy -
/// a missing row is equivalent to the defaults; SetupShopConfig creates the
/// row on first write.
///
/// BusinessDayCutoffLocal - time of day that ends one business day and starts
/// the next, in TimezoneId local time. Default 04:00 per DEC-08.
/// TimezoneId - IANA timezone for the shop. Default "Asia/Kolkata" per DEC-08.
/// CashierCashVarianceLimit - absolute cash variance a cashier may record with
/// reason, without manager approval. Default INR 100.00 per DEC-06.
/// </summary>
public class ShopConfiguration : TenantAwareEntity
{
    public TimeSpan BusinessDayCutoffLocal { get; set; } = new TimeSpan(4, 0, 0);
    public string TimezoneId { get; set; } = "Asia/Kolkata";
    public decimal CashierCashVarianceLimit { get; set; } = 100.00m;

    // C4 P0-5 (approved policy): a cashier may process a return whose server-computed
    // refund total is at most this amount; above it a 60-second single-use manager
    // ApprovalToken (Purpose = ReturnLimitException) is required. Managers/owners are
    // not limited. INR, 2dp.
    public decimal CashierReturnApprovalLimit { get; set; } = 1000.00m;

    // C4 P0-6 (approved policy): one store per shop. Pinned by the first OpenShift
    // (request StoreId, or a new id when none is supplied); every later shift must
    // use it. Null until the first shift is opened under this rule.
    public Guid? StoreId { get; set; }
}