using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Organization;

// W1 NR-02 / ENG-07: server-resolved access grant = user x shop x capability.
// Owners and super admins are group-wide and need no grants. Staff see and act only where granted.
// A grant is active while RevokedAt is null and ExpiresAt (if set) is in the future.
// Grants are never deleted: revocation keeps who/when for audit.

public enum ShopCapability
{
    View = 1,          // read the shop's data; any active grant on a shop also allows View
    Sell = 2,
    Refund = 3,
    ManageStock = 4,
    ViewCost = 5,
    OverrideRate = 6,
    Export = 7,
    ManageShop = 8,
}

public class UserShopGrant : TenantAwareEntity
{
    public Guid UserId { get; set; }
    public Guid ShopId { get; set; }
    public ShopCapability Capability { get; set; }

    public Guid GrantedByUserId { get; set; }
    public DateTime? ExpiresAt { get; set; }

    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }

    public bool IsActiveAt(DateTime utcNow) =>
        RevokedAt is null && (ExpiresAt is null || ExpiresAt > utcNow);
}