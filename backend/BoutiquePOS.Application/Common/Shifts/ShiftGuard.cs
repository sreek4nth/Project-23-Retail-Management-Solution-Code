using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Organization;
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

    // ---- W2 slice 2a (GAP-W1-021): shop and counter on transactions -------------

    public const string ShiftWithoutShopCode = "shift_without_shop";
    public const string ShopAccessDeniedCode = "shop_access_denied";
    public const string WrongShopCode = "wrong_shop";

    public const string NoOpenShopShiftMessage =
        "Open your shift at a shop and counter first. Every bill, return and refund is recorded for a shop and counter.";

    /// <summary>Shift, shop and counter to stamp on a posting. Shop and counter are null when the group has no shops.</summary>
    public sealed record PostingScope(Guid? ShiftId, Guid? ShopId, Guid? CounterId);

    /// <summary>
    /// W2 slice 2a: like ResolveForPostingAsync, plus the shop rules once the group uses shops:
    ///   - the acting user must have an open shift (for any tender, not only cash), opened at a shop;
    ///   - the user must still hold every capability in <paramref name="capabilities"/> on that shop
    ///     (owners/super admins are group-wide), and the shop must still be active;
    ///   - when the posting continues an existing document (return, exchange, refund) that carries a
    ///     shop, it must be the shift's shop. Documents made before shops were used have no shop and
    ///     may be handled in any shop the user may act in.
    /// The shop and counter always come from the server-side shift, never from the browser.
    /// A group with no shops keeps the C4 behaviour exactly (cash needs a shift; others optional).
    /// </summary>
    public static async Task<(PostingScope? Scope, string? Error, string? Code)> ResolveScopeForPostingAsync(
        IAppDbContext db, Guid tenantId, Guid userId, string? role, bool isCash,
        IReadOnlyCollection<ShopCapability> capabilities, Guid? documentShopId,
        CancellationToken cancellationToken)
    {
        var shift = await FindOpenShiftAsync(db, tenantId, userId, cancellationToken);

        if (!await ShopScopeService.ShopsInUseAsync(db, tenantId, cancellationToken))
        {
            if (shift is null && isCash)
                return (null, NoOpenShiftMessage, NoOpenShiftCode);
            return (new PostingScope(shift?.Id, null, null), null, null);
        }

        if (shift is null)
            return (null, NoOpenShopShiftMessage, NoOpenShiftCode);
        if (shift.ShopId is null)
            return (null,
                "Your open shift was opened before shops were set up. Close it and open a new shift at a shop and counter.",
                ShiftWithoutShopCode);

        foreach (var capability in capabilities)
        {
            if (!await ShopScopeService.UserHasAsync(db, tenantId, userId, role, shift.ShopId.Value, capability, cancellationToken))
                return (null,
                    $"You do not have {capability} access in the shop of your open shift.",
                    ShopAccessDeniedCode);
        }

        if (documentShopId.HasValue && documentShopId.Value != shift.ShopId.Value)
            return (null,
                "This bill belongs to another shop. It can only be handled in that shop.",
                WrongShopCode);

        return (new PostingScope(shift.Id, shift.ShopId, shift.CounterId), null, null);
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
