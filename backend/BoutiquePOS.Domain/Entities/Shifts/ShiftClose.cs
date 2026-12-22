using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Shifts;

/// <summary>
/// C4 Phase E: a versioned close record for a Shift (ADR 005 D6, D7, 5b).
///
/// Each CloseShift writes a new row. ReopenShift does not delete or edit the
/// original close; the subsequent re-close writes a new row with
/// SupersedesCloseId = original.Id. Shift.CurrentCloseId advances to the new
/// row. The original close remains queryable forever.
///
/// Variance (D6): ExpectedCash, CountedCash, and Variance (= CountedCash -
/// ExpectedCash) are stored as three separate columns. Recording a variance
/// does not clear it - counted and expected are preserved side by side.
///
/// BusinessDatesTouched: comma-separated ISO dates (e.g. "2026-11-16,2026-11-17")
/// documenting D2's cutoff-spanning attribution. A shift opened before 04:00
/// and closed after 04:00 touches two business days.
///
/// Version - 1, 2, 3, ... per Shift. Unique index (ShiftId, Version) in the
/// migration prevents a concurrent close writing Version = 1 twice.
///
/// VarianceApprovalTokenId - required when |Variance| exceeds the configured
/// cashier cash variance limit; the token is a CashVarianceException token
/// bound to (ShiftId, ExpectedCash, CountedCash, Variance, VarianceReason) and
/// is consumed in the same transaction as this close row.
/// </summary>
public class ShiftClose : TenantAwareEntity
{
    public Guid ShiftId { get; set; }
    public int Version { get; set; }

    public decimal ExpectedCash { get; set; }
    public decimal CountedCash { get; set; }
    public decimal Variance { get; set; }

    public string? VarianceReason { get; set; }
    public Guid? VarianceApprovalTokenId { get; set; }

    public string BusinessDatesTouched { get; set; } = string.Empty;

    public DateTime ClosedAt { get; set; }
    public Guid ClosedByUserId { get; set; }

    public Guid? SupersedesCloseId { get; set; }

    // W4 slice 5 (CTL-04): the note-by-note count, when the cashier entered one (JSON list of value and count).
    public string? DenominationsJson { get; set; }
}