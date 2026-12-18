using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities;

// W1 slice 8b (ADM-20/OPS-21/OPS-22): the Owner lets one support account in for a limited time.
// Kept for history: never deleted; stopping early sets RevokedAt.
public class SupportAccessGrant : TenantAwareEntity
{
    public Guid UserId { get; set; }            // the support account
    public Guid GrantedByUserId { get; set; }   // the Owner who opened it
    public string Reason { get; set; } = string.Empty;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }

    public bool IsOpenAt(DateTime utcNow) => RevokedAt == null && StartsAt <= utcNow && utcNow < EndsAt;
}
