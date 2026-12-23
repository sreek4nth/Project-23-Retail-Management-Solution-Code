using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Operations;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Operations;

// ---------------------------------------------------------------------------------------------------------------
// W5.1-3 (W5.1-03; NR-09, NR-22; POS-18, OPS-11, OPS-13): measured server time of postings, from the operation
// journal (W2-7), for the unified admin centre.
//   - Per operation type: how many attempts, posted, failed, still pending, uncertain (no outcome recorded) and
//     retried; and for first attempts that finished, the time from the request start to the recorded outcome:
//     p50, p95 and the slowest (nearest-rank percentiles).
//   - This is server time only (no network time to the counter, no lookup or scan time; those are measured on the
//     counter and by the load script). No target is applied: none is approved (GAP-W5-002, DEC-10).
//   - Bounded: at most 31 days and the newest 20,000 attempts; "Truncated" says when more existed.
//   - Owner / manager only, with the same visibility as the operation status list (the shops the user can see).
// ---------------------------------------------------------------------------------------------------------------
public static class OperationTimingErrors
{
    public const string Forbidden = "timings_forbidden";
    public const string Range = "timings_range";
}

public class GetOperationTimings_Query : IRequest<Result<OperationTimings_Response>>
{
    public DateTime? From { get; set; }   // UTC, inclusive; default 24 hours before To
    public DateTime? To { get; set; }     // UTC, exclusive; default now
}

public class OperationTimingRow
{
    public string OperationType { get; set; } = string.Empty;
    public string TypeName { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public int Posted { get; set; }
    public int Failed { get; set; }
    public int Pending { get; set; }
    public int Uncertain { get; set; }
    public int Retried { get; set; }
    public int Timed { get; set; }
    public long? P50Ms { get; set; }
    public long? P95Ms { get; set; }
    public long? MaxMs { get; set; }
}

public class OperationTimings_Response
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public List<OperationTimingRow> Rows { get; set; } = new();
    public bool Truncated { get; set; }
    public bool LimitedToYourShops { get; set; }
    public string Basis { get; set; } = "Server time from the start of the request to its recorded outcome, first attempts only. Network time to the counter is not included.";
    public string Target { get; set; } = "No approved target: times are recorded only (GAP-W5-002, DEC-10).";
}

public static class Percentile
{
    /// <summary>Nearest-rank percentile of sorted values (p in 0..100); null when there are none.</summary>
    public static long? NearestRank(IReadOnlyList<long> sorted, double p)
    {
        if (sorted.Count == 0) return null;
        var rank = (int)Math.Ceiling(p / 100.0 * sorted.Count);
        return sorted[Math.Clamp(rank, 1, sorted.Count) - 1];
    }
}

public class GetOperationTimings_Handler : IRequestHandler<GetOperationTimings_Query, Result<OperationTimings_Response>>
{
    public const int MaxRows = 20_000;
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetOperationTimings_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<OperationTimings_Response>> Handle(GetOperationTimings_Query request, CancellationToken ct)
    {
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<OperationTimings_Response>.Failure("Only an owner or manager can see posting times.", OperationTimingErrors.Forbidden);

        var to = request.To is DateTime t ? DateTime.SpecifyKind(t, t.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : t.Kind).ToUniversalTime() : DateTime.UtcNow;
        var from = request.From is DateTime f ? DateTime.SpecifyKind(f, f.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : f.Kind).ToUniversalTime() : to.AddHours(-24);
        if (from >= to) return Result<OperationTimings_Response>.Failure("The start must be before the end.", OperationTimingErrors.Range);
        if (to - from > TimeSpan.FromDays(31)) return Result<OperationTimings_Response>.Failure("Choose at most 31 days.", OperationTimingErrors.Range);

        var tenantId = _tenant.TenantId;
        var attempts = _db.OperationAttempts.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.StartedAt >= from && a.StartedAt < to);

        var visible = await ShopScopeService.VisibleShopIdsAsync(_db, tenantId, _user.UserId, _user.Role, ct);
        if (visible is not null)
        {
            var ids = visible.ToList();
            attempts = attempts.Where(a => a.ShopId == null || ids.Contains(a.ShopId.Value));
        }

        var rows = await attempts
            .OrderByDescending(a => a.StartedAt)
            .Take(MaxRows + 1)
            .Select(a => new { a.OperationType, a.Status, a.AttemptCount, a.StartedAt, a.LastAttemptAt, a.FinishedAt })
            .ToListAsync(ct);
        var truncated = rows.Count > MaxRows;
        if (truncated) rows = rows.Take(MaxRows).ToList();

        var cutoff = DateTime.UtcNow - OperationStatusText.PendingWindow;
        var result = rows
            .GroupBy(r => r.OperationType)
            .Select(g =>
            {
                var timed = g.Where(r => r.AttemptCount == 1 && r.FinishedAt != null
                                         && (r.Status == OperationAttemptStatus.Posted || r.Status == OperationAttemptStatus.Failed))
                    .Select(r => (long)Math.Max(0, (r.FinishedAt!.Value - r.StartedAt).TotalMilliseconds))
                    .OrderBy(ms => ms)
                    .ToList();
                return new OperationTimingRow
                {
                    OperationType = g.Key,
                    TypeName = OperationStatusText.TypeName(g.Key),
                    Attempts = g.Count(),
                    Posted = g.Count(r => r.Status == OperationAttemptStatus.Posted),
                    Failed = g.Count(r => r.Status == OperationAttemptStatus.Failed),
                    Pending = g.Count(r => r.Status == OperationAttemptStatus.Pending && r.LastAttemptAt >= cutoff),
                    Uncertain = g.Count(r => r.Status == OperationAttemptStatus.Pending && r.LastAttemptAt < cutoff),
                    Retried = g.Count(r => r.AttemptCount > 1),
                    Timed = timed.Count,
                    P50Ms = Percentile.NearestRank(timed, 50),
                    P95Ms = Percentile.NearestRank(timed, 95),
                    MaxMs = timed.Count > 0 ? timed[^1] : null,
                };
            })
            .OrderByDescending(r => r.Attempts)
            .ToList();

        return Result<OperationTimings_Response>.Success(new OperationTimings_Response
        {
            From = from, To = to, Rows = result, Truncated = truncated, LimitedToYourShops = visible is not null,
        });
    }
}
