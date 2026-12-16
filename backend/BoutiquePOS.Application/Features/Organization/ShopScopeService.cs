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

    public async Task<bool> HasAsync(Guid shopId, ShopCapability capability, CancellationToken cancellationToken = default)
    {
        var scope = await GetScopeAsync(capability, cancellationToken);
        if (!scope.AllShops)
            return scope.ShopIds.Contains(shopId);

        // Group-wide users: the shop must still exist, be active and belong to this group.
        return await _context.Shops.AsNoTracking()
            .AnyAsync(s => s.Id == shopId && s.TenantId == _tenant.TenantId && s.IsActive, cancellationToken);
    }
}