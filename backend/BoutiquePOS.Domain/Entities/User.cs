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

    // W6-0a (GAP-W6-002, cross-track F-48): raised by the database (trigger trg_users_session_version) whenever
    // IsActive, Role or PasswordHash changes. Every login token carries the version it was issued with; the server
    // refuses a token whose version is older, so switching a user off (and on again) or changing the role ends the
    // old sessions at once. Not set by the application.
    public int SessionVersion { get; set; }

    // C2: Offline identity lockout (DEF-04)
    public int FailedLoginCount { get; set; } = 0;
    public DateTime? LockedUntil { get; set; }

    // W1 slice 8b (ADM-20/OPS-21): a support account can log in and use the API only while the
    // Owner has given it an open support grant (SupportAccessGrant). False for every existing user.
    public bool IsSupportAccount { get; set; }
}
