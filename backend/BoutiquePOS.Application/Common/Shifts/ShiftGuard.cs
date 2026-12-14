using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Shifts;

/// <summary>
/// C4 P0-6 (approved policy "require open shift"): every cash-affecting posting
/// (a sale with any cash tender, a cash refund, a cash collection, a cash supplier
/// payment) must be attributed to the acting user's open shift, persisted as
/// ShiftId on the posted row. Non-cash postings are stamped with the shift when
/// one is open and left null otherwise.
///
/// Concurrency: inside a transaction the shift row is read FOR SHARE, so it stays
/// share-locked until the posting commits. CloseShift reads the same row FOR UPDATE,
/// so a close waits for in-flight postings and a posting that starts after a close
/// re-evaluates "Status = Open" against the committed row and finds no shift. A
/// posting can therefore never land on a shift whose expected cash was already
/// computed.
/// </summary>
public static class ShiftGuard
{
    public const string NoOpenShiftCode = "no_open_shift";

    public const string NoOpenShiftMessage =
        "Open your shift before taking or paying out cash. Cash must be counted against a shift.";

    /// <summary>
    /// The acting user's open shift, or null. Share-locked when a transaction is active.
    /// </summary>
    public static async Task<Shift?> FindOpenShiftAsync(
        IAppDbContext db, Guid tenantId, Guid userId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            return await db.Shifts
                .FromSqlRaw(
                    "SELECT * FROM shifts WHERE \"TenantId\" = {0} AND \"CashierUserId\" = {1} AND \"Status\" = {2} FOR SHARE",
                    tenantId, userId, (int)ShiftStatus.Open)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(cancellationToken);
        }

        return await db.Shifts
            .FirstOrDefaultAsync(s => s.TenantId == tenantId
                                   && s.CashierUserId == userId
                                   && s.Status == ShiftStatus.Open,
                                 cancellationToken);
    }

    /// <summary>
    /// Resolves the ShiftId to stamp on a posting. When <paramref name="isCash"/> is
    /// true and the user has no open shift, returns a failure (code no_open_shift).
    /// </summary>
    public static async Task<(Guid? ShiftId, string? Error)> ResolveForPostingAsync(
        IAppDbContext db, Guid tenantId, Guid userId, bool isCash, CancellationToken cancellationToken)
    {
        var shift = await FindOpenShiftAsync(db, tenantId, userId, cancellationToken);
        if (shift is null && isCash)
            return (null, NoOpenShiftMessage);
        return (shift?.Id, null);
    }

    /// <summary>
    /// Loads a specific shift by Id, share-locked when a transaction is active -
    /// the same FOR SHARE semantics as FindOpenShiftAsync, keyed by ShiftId
    /// instead of by cashier. For handlers (e.g. RecordCashMovement) that post
    /// against an explicit ShiftId rather than "my own open shift", so a manual
    /// cash movement still participates in the FOR SHARE/FOR UPDATE handshake
    /// CloseShift relies on, and can't land between ComputeExpectedCashAsync's
    /// read and the close's commit.
    /// </summary>
    public static async Task<Shift?> FindByIdAsync(
        IAppDbContext db, Guid tenantId, Guid shiftId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            return await db.Shifts
                .FromSqlRaw(
                    "SELECT * FROM shifts WHERE \"Id\" = {0} AND \"TenantId\" = {1} FOR SHARE",
                    shiftId, tenantId)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(cancellationToken);
        }

        return await db.Shifts
            .FirstOrDefaultAsync(s => s.Id == shiftId && s.TenantId == tenantId, cancellationToken);
    }
}
