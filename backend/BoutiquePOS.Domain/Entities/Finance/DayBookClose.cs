using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Finance;

/// <summary>
/// W4 slice 4 (NR-18, CTL-04; check W4-03): one close of a shop's DayBook for one business day.
///
/// Each close is a new version (1, 2, 3 ...); an older version is never changed or deleted. TotalsJson keeps
/// the DayBook lines exactly as they were at the close, so anything posted to that day afterwards shows as a
/// traceable change against the closed version instead of silently changing it. Closing does not balance
/// anything: expected cash, counted cash and the variance are stored side by side as they are.
/// </summary>
public class DayBookClose : TenantAwareEntity
{
    public Guid ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public int Version { get; set; }

    public DateTime ClosedAt { get; set; }
    public Guid ClosedByUserId { get; set; }
    public string? Note { get; set; }
    public Guid? SupersedesCloseId { get; set; }

    public decimal ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? Variance { get; set; }

    public string TotalsJson { get; set; } = "{}";
}
