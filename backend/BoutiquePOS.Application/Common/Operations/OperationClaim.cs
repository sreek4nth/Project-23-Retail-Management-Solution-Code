using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Operations;

/// <summary>
/// W4 slice 8 (UX-05; contract: "network failure and post-response uncertainty display Check status using
/// operation ID; never show false success"): the same Idempotency-Key claim the C4/W2 postings use, for the W4
/// postings (expense, DayBook close, payment check, delivery create and steps). Called inside the handler's
/// transaction: the claim row commits with the posting or not at all, so the operation status screen can say
/// for certain whether it was posted, and the same key and request returns the first result instead of posting
/// again. A request without a key behaves as before.
/// </summary>
public static class OperationClaim
{
    public const string KeyConflict = "operation_key_conflict";

    public static string Fingerprint(object request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request))));

    /// <summary>Claims the key, or returns the stored result (Replay) or a conflict error.</summary>
    public static async Task<(bool Replay, T? Stored, string? Error)> ClaimAsync<T>(
        IAppDbContext db, Guid tenantId, string? key, string operationType, string fingerprint, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) return (false, default, null);
        key = key.Trim();
        if (key.Length > OperationJournal.MaxKeyLength) return (false, default, "The Idempotency-Key is too long.");
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
            VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {key}, {operationType}, {fingerprint}, {string.Empty})
            ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", ct);
        if (claimed == 1) return (false, default, null);

        var existing = await db.PostedOperations.AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.OperationKey == key)
            .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
            .FirstAsync(ct);
        if (existing.OperationType != operationType || existing.RequestFingerprint != fingerprint)
            return (false, default, "This Idempotency-Key was already used with a different request.");
        if (string.IsNullOrEmpty(existing.ResponseJson))
            throw new InvalidOperationException("Stored response for this operation key is empty.");
        return (true, JsonSerializer.Deserialize<T>(existing.ResponseJson), null);
    }

    /// <summary>Stores the result in the claimed row, in the same transaction as the posting.</summary>
    public static async Task StoreAsync<T>(IAppDbContext db, Guid tenantId, string? key, T response, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        var stored = await db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE posted_operations SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
            WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {key.Trim()}", ct);
        if (stored != 1) throw new InvalidOperationException("Operation key row was not found when storing the response.");
    }
}
