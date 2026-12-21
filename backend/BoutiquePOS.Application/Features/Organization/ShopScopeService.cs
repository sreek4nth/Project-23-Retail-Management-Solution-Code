using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

/// <summary>
/// W1 NR-02 / ENG-07: resolves which shops the current user may use, on the server, from active grants.
/// Owners and super admins are group-wide (all shops of their group). Everyone else: only shops with an
/// active grant (not revoked, not expired), and nothing at all if the user is inactive or not in this group.
/// </summary>
public interface IShopScopeService
{
    Task<ShopScope> GetScopeAsync(ShopCapability capability, CancellationToken cancellationToken = default);
    Task<bool> HasAsync(Guid shopId, ShopCapability capability, CancellationToken cancellationToken = default);
}

/// <summary>AllShops = group-wide. Otherwise only ShopIds.</summary>
public sealed record ShopScope(bool AllShops, IReadOnlySet<Guid> ShopIds)
{
    public static readonly ShopScope None = new(false, new HashSet<Guid>());
    public bool Includes(Guid shopId) => AllShops || ShopIds.Contains(shopId);
}

public class ShopScopeService : IShopScopeService
{
    public static readonly string[] GroupWideRoles = { "BoutiqueOwner", "SuperAdmin" };

    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public ShopScopeService(IAppDbContext context, ITenantContext tenant, ICurrentUserContext user)
    {
        _context = context;
        _tenant = tenant;
        _user = user;
    }

    public static bool IsGroupWideRole(string? role) =>
        role is not null && GroupWideRoles.Contains(role, StringComparer.Ordinal);

    public async Task<ShopScope> GetScopeAsync(ShopCapability capability, CancellationToken cancellationToken = default)
    {
        var tenantId = _tenant.TenantId;
        var userId = _user.UserId;

        // Users are not tenant-filtered by EF, so check the tenant explicitly. Inactive users get nothing.
        var active = await _context.Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId && u.TenantId == tenantId && u.IsActive, cancellationToken);
        if (!active)
            return ShopScope.None;

        if (IsGroupWideRole(_user.Role))
            return new ShopScope(true, new HashSet<Guid>());

        var now = DateTime.UtcNow;
        var query = _context.UserShopGrants.AsNoTracking()
            .Where(g => g.TenantId == tenantId && g.UserId == userId
                        && g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now));

        // View is implied by any active grant on the shop; other capabilities must be granted explicitly.
        if (capability != ShopCapability.View)
            query = query.Where(g => g.Capability == capability);

        var grantedShopIds = await query.Select(g => g.ShopId).Distinct().ToListAsync(cancellationToken);

        // Only active shops of this group count.
        var shopIds = await _context.Shops.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.IsActive && grantedShopIds.Contains(s.Id))
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);

        return new ShopScope(false, shopIds.ToHashSet());
    }

    public Task<bool> HasAsync(Guid shopId, ShopCapability capability, CancellationToken cancellationToken = default) =>
        UserHasAsync(_context, _tenant.TenantId, _user.UserId, _user.Role, shopId, capability, cancellationToken);

    /// <summary>
    /// The same rule as GetScopeAsync, for one shop and any user (W2 slice 2a: also used for the
    /// cashier a shift is opened for, and from static posting helpers). The user must be active in
    /// this group and the shop active and in this group. Owners and super admins are group-wide;
    /// everyone else needs an active grant (any grant gives View; other capabilities explicitly).
    /// </summary>
    public static async Task<bool> UserHasAsync(
        IAppDbContext context, Guid tenantId, Guid userId, string? role,
        Guid shopId, ShopCapability capability, CancellationToken cancellationToken = default)
    {
        var active = await context.Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId && u.TenantId == tenantId && u.IsActive, cancellationToken);
        if (!active)
            return false;

        var shopActive = await context.Shops.AsNoTracking()
            .AnyAsync(s => s.Id == shopId && s.TenantId == tenantId && s.IsActive, cancellationToken);
        if (!shopActive)
            return false;

        if (IsGroupWideRole(role))
            return true;

        var now = DateTime.UtcNow;
        return await context.UserShopGrants.AsNoTracking()
            .AnyAsync(g => g.TenantId == tenantId && g.UserId == userId && g.ShopId == shopId
                           && g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now)
                           && (capability == ShopCapability.View || g.Capability == capability),
                      cancellationToken);
    }

    /// <summary>
    /// W2 slice 2a: shop rules apply once the group has created any shop (active or not). A group
    /// with no shops keeps the single-store C4 behaviour. Existing records are never changed.
    /// </summary>
    public static Task<bool> ShopsInUseAsync(IAppDbContext context, Guid tenantId, CancellationToken cancellationToken = default) =>
        context.Shops.AsNoTracking().IgnoreQueryFilters().AnyAsync(s => s.TenantId == tenantId, cancellationToken);

    /// <summary>
    /// W2 slice 3 (GAP-W1-024, sir's W2 item 5): may this user see cost prices? Conservative
    /// default: owners and super admins, plus staff given ViewCost on at least one active shop.
    /// Cost is one value per item (not per shop), so any ViewCost grant is enough. Hiding the
    /// value on screen is not the control: the server leaves it out of the response.
    /// </summary>
    public static async Task<bool> CanViewCostAsync(
        IAppDbContext context, Guid tenantId, Guid userId, string? role, CancellationToken cancellationToken = default)
    {
        var active = await context.Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId && u.TenantId == tenantId && u.IsActive, cancellationToken);
        if (!active)
            return false;
        if (IsGroupWideRole(role))
            return true;

        var now = DateTime.UtcNow;
        return await context.UserShopGrants.AsNoTracking()
            .Where(g => g.TenantId == tenantId && g.UserId == userId && g.Capability == ShopCapability.ViewCost
                        && g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now))
            .Join(context.Shops.AsNoTracking().Where(s => s.TenantId == tenantId && s.IsActive),
                  g => g.ShopId, s => s.Id, (g, s) => g.Id)
            .AnyAsync(cancellationToken);
    }

    /// <summary>
    /// W2 slice 2a: shops whose records this user may list. Null means every shop (owners and super
    /// admins). An inactive user gets an empty set. Records with no shop are listed for everyone.
    /// </summary>
    public static async Task<IReadOnlySet<Guid>?> VisibleShopIdsAsync(
        IAppDbContext context, Guid tenantId, Guid userId, string? role, CancellationToken cancellationToken = default)
    {
        var active = await context.Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId && u.TenantId == tenantId && u.IsActive, cancellationToken);
        if (!active)
            return new HashSet<Guid>();
        if (IsGroupWideRole(role))
            return null;

        var now = DateTime.UtcNow;
        var granted = await context.UserShopGrants.AsNoTracking()
            .Where(g => g.TenantId == tenantId && g.UserId == userId
                        && g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now))
            .Select(g => g.ShopId).Distinct().ToListAsync(cancellationToken);
        var ids = await context.Shops.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.IsActive && granted.Contains(s.Id))
            .Select(s => s.Id).ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }

    /// <summary>
    /// W2 slice 2a: may this user read a record stamped with <paramref name="shopId"/>? Records with
    /// no shop (made before shops were used) stay visible as before. Otherwise View on that shop.
    /// </summary>
    public static async Task<bool> CanViewRecordAsync(
        IAppDbContext context, Guid tenantId, Guid userId, string? role, Guid? shopId,
        CancellationToken cancellationToken = default)
    {
        if (shopId is null)
            return true;
        // Group-wide users may read records of inactive shops too.
        if (IsGroupWideRole(role))
            return await context.Users.AsNoTracking()
                .AnyAsync(u => u.Id == userId && u.TenantId == tenantId && u.IsActive, cancellationToken);
        return await UserHasAsync(context, tenantId, userId, role, shopId.Value, ShopCapability.View, cancellationToken);
    }
}