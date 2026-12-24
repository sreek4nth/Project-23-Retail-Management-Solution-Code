using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Interfaces;

namespace BoutiquePOS.Application.Common;

/// <summary>
/// W5.1-0a (GAP-W5-001, W5 review 6.3): the shop limit for the older C4 screens and APIs that read the
/// whole business (dashboard summary, daily reconciliation, stock ledger and valuation, audit log,
/// customer purchase history). Whole-business figures are only for users allowed to see every shop
/// (owners and super admins), or for a business that has not set up shops (single store, C4 behaviour).
/// Everyone else either gets only the records of their granted shops, or - where a record has no shop
/// to filter by - a refusal with <see cref="OutsideYourShops"/>. Enforced on the server, not on screen.
/// A record made before shops were used (no shop on it) belongs to the main shop, as in W5 reports.
/// </summary>
public static class LegacyReportScope
{
    public const string OutsideYourShops = "outside_your_shops";

    public const string WholeBusinessOnly =
        "This screen covers every shop of the business. Only a user who can see every shop may open it.";

    public sealed record Scope(bool Everything, IReadOnlySet<Guid> ShopIds, bool IncludeUnassigned);

    private static readonly IReadOnlySet<Guid> NoShops = new HashSet<Guid>();

    /// <summary>The shops whose records this user may read in a legacy report.</summary>
    public static async Task<Scope> ForAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user, CancellationToken ct)
    {
        if (!await ShopScopeService.ShopsInUseAsync(db, tenantId, ct))
            return new Scope(true, NoShops, true);
        var visible = await ShopScopeService.VisibleShopIdsAsync(db, tenantId, user.UserId, user.Role, ct);
        if (visible is null)
            return new Scope(true, NoShops, true);
        var main = await FinanceBooks.MainAsync(db, tenantId, ct);
        return new Scope(false, visible, main.ShopId is Guid m && visible.Contains(m));
    }

    /// <summary>May this user open a screen that has no shop on its records (it always shows the whole business)?</summary>
    public static async Task<bool> WholeBusinessAllowedAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user, CancellationToken ct)
    {
        var scope = await ForAsync(db, tenantId, user, ct);
        return scope.Everything;
    }

    /// <summary>W6-0b (GAP-W5-001): may this user read or act on one record stamped with this shop (null = made before shops)?</summary>
    public static async Task<bool> RecordAllowedAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user, Guid? shopId, CancellationToken ct) =>
        Includes(await ForAsync(db, tenantId, user, ct), shopId);

    /// <summary>Is a record stamped with this shop (null = made before shops) inside the scope?</summary>
    public static bool Includes(Scope scope, Guid? shopId) =>
        scope.Everything || (shopId is Guid s ? scope.ShopIds.Contains(s) : scope.IncludeUnassigned);
}
