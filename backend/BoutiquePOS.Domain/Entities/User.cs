using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Enums;

namespace BoutiquePOS.Domain.Entities;

public class User : BaseEntity
{
    public Guid TenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;

    // C3 DEC-06: manager PIN for approving >10% discounts and price overrides.
    // Only set for users with role StoreManager / BoutiqueOwner / SuperAdmin.
    // Nullable because cashiers do not have PINs. Hashed with IPasswordHasher
    // (same BCrypt as PasswordHash) - NEVER store the plain PIN.
    public string? PinHash { get; set; }

    // Set whenever PinHash is set or rotated. Used for audit / age reporting.
    public DateTime? PinSetAt { get; set; }
    public string FullName { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Cashier;
    public bool IsActive { get; set; } = true;

    // C2: Offline identity lockout (DEF-04)
    public int FailedLoginCount { get; set; } = 0;
    public DateTime? LockedUntil { get; set; }
}
