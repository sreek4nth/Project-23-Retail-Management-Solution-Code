using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Application.Common;

/// <summary>
/// Server-side role checks against the role claim actually issued at login
/// (UserRole enum names: SuperAdmin, BoutiqueOwner, StoreManager, Cashier).
/// C4 correction: handlers previously compared against "Owner"/"Manager", which
/// no issued token ever carries, so real managers were always denied.
/// </summary>
public static class RoleNames
{
    public static bool IsManagerOrAbove(string? role) =>
        role == nameof(UserRole.StoreManager)
        || role == nameof(UserRole.BoutiqueOwner)
        || role == nameof(UserRole.SuperAdmin);

    public static bool IsCashierOnly(string? role) =>
        !IsManagerOrAbove(role);
}
