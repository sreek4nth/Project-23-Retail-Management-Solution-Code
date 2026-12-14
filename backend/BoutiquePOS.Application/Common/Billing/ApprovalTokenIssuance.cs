using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Billing;

/// <summary>
/// C4 NEW-4: approval_tokens allows one UNCONSUMED, NON-SUPERSEDED token per
/// (ReferenceEntityType, ReferenceEntityId). A token that expired unused is never
/// consumed, so without this step every later approval for the same entity failed with
/// a unique-index violation (HTTP 500).
///
/// Before issuing a token bound to an entity:
///   - expired, unconsumed tokens for that entity are marked SupersededAt (kept for
///     audit, never deleted; they were already unusable because consumers reject
///     expired tokens);
///   - if a still-valid unconsumed token exists, issuance is refused with a readable
///     message instead of a database error.
/// </summary>
public static class ApprovalTokenIssuance
{
    public static async Task<string?> PrepareForIssueAsync(
        IAppDbContext db, ApprovalToken token, CancellationToken cancellationToken)
    {
        if (token.ReferenceEntityType is null || token.ReferenceEntityId is null)
            return null;

        var type = token.ReferenceEntityType;
        var id   = token.ReferenceEntityId.Value;
        var now  = DateTime.UtcNow;

        await db.ApprovalTokens
            .Where(t => t.TenantId == token.TenantId
                     && t.ReferenceEntityType == type
                     && t.ReferenceEntityId == id
                     && t.ConsumedAt == null
                     && t.SupersededAt == null
                     && t.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.SupersededAt, now), cancellationToken);

        var pendingUntil = await db.ApprovalTokens
            .Where(t => t.TenantId == token.TenantId
                     && t.ReferenceEntityType == type
                     && t.ReferenceEntityId == id
                     && t.ConsumedAt == null
                     && t.SupersededAt == null
                     && t.ExpiresAt > now)
            .Select(t => (DateTime?)t.ExpiresAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (pendingUntil is null)
            return null;

        var seconds = Math.Max(1, (int)Math.Ceiling((pendingUntil.Value - now).TotalSeconds));
        return $"An approval for this item is already pending and expires in {seconds} second(s). " +
               "Use it, or request a new one after it expires.";
    }
}
