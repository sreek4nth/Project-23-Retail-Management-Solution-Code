using System.Text.RegularExpressions;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Admin;
using BoutiquePOS.Domain.Entities.Operations;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Admin;

// ---------------------------------------------------------------------------------------------------------------
// W5 slice 6 (W5-07; NR-22; ADM-18, OPS-18, OPS-20): backup status from recorded evidence only, and a redacted
// diagnostic export.
//   - Backup: the owner records each backup run and each restore test (from the backup script's output: time, size,
//     SHA-256). The status is worked out from these records only: last good backup, last failure, and whether the
//     latest good backup has been restore-tested. The system never says a backup is recoverable before a restore test
//     of that backup was recorded as succeeded. The approved policy (frequency, retention) is a setting; "not_set"
//     (default) claims no policy and nothing is called overdue. DEC-10 (recovery targets) is open.
//   - Diagnostics: the owner (or super admin) downloads a file with versions, migrations, counts, recent failure codes,
//     bulk jobs, backup status and setting values. No names, e-mails, phone numbers, GSTINs, UPI IDs, free text, amounts
//     or secrets are included; every text is also passed through a redactor. Anyone else is refused, and the refusal is
//     recorded in the audit log (as is every export).
// ---------------------------------------------------------------------------------------------------------------

public static class AdminErrors
{
    public const string Forbidden = "admin_forbidden";
    public const string Invalid = "admin_invalid";
}

internal static class AdminAccess
{
    public static bool IsOwner(ICurrentUserContext u) => u.Role is nameof(UserRole.BoutiqueOwner) or nameof(UserRole.SuperAdmin);
}

/// <summary>Removes personal data and secrets from text that goes into a diagnostic file.</summary>
public static class Redactor
{
    private static readonly (Regex Pattern, string Replacement)[] Rules =
    {
        (new Regex(@"eyJ[\w-]+\.[\w-]+\.[\w-]+", RegexOptions.Compiled), "[token]"),
        (new Regex(@"(?i)\b(password|pwd|user id|uid|username|host|server|secret|apikey|api_key|token)\s*=\s*[^;\s]+", RegexOptions.Compiled), "$1=[hidden]"),
        (new Regex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+", RegexOptions.Compiled), "[email]"),
        (new Regex(@"[\w.-]{2,}@[A-Za-z]{2,}\b", RegexOptions.Compiled), "[upi-id]"),
        (new Regex(@"\b\d{2}[A-Z]{5}\d{4}[A-Z][A-Z\d]Z[A-Z\d]\b", RegexOptions.Compiled), "[gstin]"),
        (new Regex(@"(?<!\d)(\+?91[\s-]?)?\d{5}[\s-]?\d{5}(?!\d)", RegexOptions.Compiled), "[phone]"),
        (new Regex(@"\d{11,}", RegexOptions.Compiled), "[number]"),
    };

    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var s = text;
        foreach (var (pattern, replacement) in Rules) s = pattern.Replace(s, replacement);
        return s.Length > 200 ? s[..200] : s;
    }
}

// =================================================================================================================
// Backup evidence and status
// =================================================================================================================

public class BackupRecordItem
{
    public Guid RecordId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public DateTime RanAt { get; set; }
    public string Method { get; set; } = string.Empty;
    public long? SizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public string? RestoredSha256 { get; set; }
    public string? Notes { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTime RecordedAt { get; set; }
}

public class BackupStatus
{
    /// <summary>NoEvidence | NoPolicy | OnSchedule | Overdue.</summary>
    public string State { get; set; } = "NoEvidence";
    public string Frequency { get; set; } = "not_set";
    public int RetentionDays { get; set; }
    public DateTime? LastSucceededAt { get; set; }
    public string? LastSucceededSha256 { get; set; }
    public DateTime? LastFailedAt { get; set; }
    public bool FailedSinceLastSuccess { get; set; }
    /// <summary>Verified | OlderOnly | None.</summary>
    public string Restore { get; set; } = "None";
    public DateTime? LastRestoreTestAt { get; set; }
    public List<string> Messages { get; set; } = new();
}

public class BackupOverview
{
    public BackupStatus Status { get; set; } = new();
    public List<BackupRecordItem> Records { get; set; } = new();
}

public static class BackupStatusCalculator
{
    public static BackupStatus Compute(IReadOnlyList<BackupRecordItem> records, string frequency, int retentionDays, DateTime now)
    {
        var s = new BackupStatus { Frequency = frequency, RetentionDays = retentionDays };
        var ok = records.Where(r => r.Kind == "Backup" && r.Outcome == "Succeeded").OrderByDescending(r => r.RanAt).FirstOrDefault();
        var failed = records.Where(r => r.Kind == "Backup" && r.Outcome == "Failed").OrderByDescending(r => r.RanAt).FirstOrDefault();
        var restores = records.Where(r => r.Kind == "RestoreTest" && r.Outcome == "Succeeded").OrderByDescending(r => r.RanAt).ToList();
        s.LastSucceededAt = ok?.RanAt;
        s.LastSucceededSha256 = ok?.Sha256;
        s.LastFailedAt = failed?.RanAt;
        s.FailedSinceLastSuccess = failed is not null && (ok is null || failed.RanAt > ok.RanAt);
        s.LastRestoreTestAt = restores.FirstOrDefault()?.RanAt;

        if (ok is null)
        {
            s.State = "NoEvidence";
            s.Messages.Add("No successful backup has been recorded. Run the backup and record its result here.");
        }
        else if (frequency == "not_set")
        {
            s.State = "NoPolicy";
            s.Messages.Add("No backup policy has been approved (DEC-10), so nothing is called overdue. Only the recorded backups are shown.");
        }
        else
        {
            var allowed = frequency == "daily" ? TimeSpan.FromHours(26) : TimeSpan.FromDays(8);
            s.State = now - ok.RanAt > allowed ? "Overdue" : "OnSchedule";
            s.Messages.Add(s.State == "Overdue"
                ? $"The last recorded backup is older than the approved {frequency} policy allows."
                : $"The last recorded backup is within the approved {frequency} policy.");
        }
        if (s.FailedSinceLastSuccess) s.Messages.Add("The most recent backup attempt failed.");

        if (ok is not null && ok.Sha256 is not null && restores.Any(r => r.RestoredSha256 == ok.Sha256))
        {
            s.Restore = "Verified";
            s.Messages.Add("A restore of the latest backup was tested and recorded as succeeded.");
        }
        else if (restores.Count > 0)
        {
            s.Restore = "OlderOnly";
            s.Messages.Add("Only an older backup has been restore-tested. The latest backup has not been restore-tested.");
        }
        else
        {
            s.Restore = "None";
            s.Messages.Add("No restore has been tested and recorded, so recovery is not verified.");
        }
        s.Messages.Add("This status comes only from the records entered here; the system did not take or check these backups itself.");
        return s;
    }

    public static async Task<(string Frequency, int Retention)> PolicyAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var frequency = await ShopSettings.ValueAsync(db, tenantId, null, "backup.frequency", ct);
        var retention = int.Parse(await ShopSettings.ValueAsync(db, tenantId, null, "backup.retention_days", ct), System.Globalization.CultureInfo.InvariantCulture);
        return (frequency, retention);
    }

    public static async Task<List<BackupRecordItem>> RecordsAsync(IAppDbContext db, Guid tenantId, int take, CancellationToken ct)
    {
        var rows = await db.BackupRecords.AsNoTracking().Where(r => r.TenantId == tenantId)
            .OrderByDescending(r => r.RanAt).ThenByDescending(r => r.RecordedAt).Take(take).ToListAsync(ct);
        var ids = rows.Select(r => r.RecordedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(r => new BackupRecordItem
        {
            RecordId = r.Id, Kind = r.Kind, Outcome = r.Outcome, RanAt = r.RanAt, Method = r.Method, SizeBytes = r.SizeBytes,
            Sha256 = r.Sha256, RestoredSha256 = r.RestoredSha256, Notes = r.Notes,
            RecordedBy = names.TryGetValue(r.RecordedByUserId, out var n) ? n : "", RecordedAt = r.RecordedAt,
        }).ToList();
    }
}

public class GetBackupOverview_Query : IRequest<Result<BackupOverview>> { }

public class GetBackupOverview_Handler : IRequestHandler<GetBackupOverview_Query, Result<BackupOverview>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetBackupOverview_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<BackupOverview>> Handle(GetBackupOverview_Query q, CancellationToken ct)
    {
        if (!AdminAccess.IsOwner(_user)) return Result<BackupOverview>.Failure("Only the owner can see the backup records.", AdminErrors.Forbidden);
        var tenantId = _tenant.TenantId;
        var records = await BackupStatusCalculator.RecordsAsync(_db, tenantId, 50, ct);
        var all = await BackupStatusCalculator.RecordsAsync(_db, tenantId, 500, ct);
        var (frequency, retention) = await BackupStatusCalculator.PolicyAsync(_db, tenantId, ct);
        return Result<BackupOverview>.Success(new BackupOverview
        {
            Status = BackupStatusCalculator.Compute(all, frequency, retention, DateTime.UtcNow),
            Records = records,
        });
    }
}

public class RecordBackup_Command : IRequest<Result<BackupOverview>>
{
    /// <summary>"Backup" or "RestoreTest".</summary>
    public string Kind { get; set; } = "Backup";
    /// <summary>"Succeeded" or "Failed".</summary>
    public string Outcome { get; set; } = "Succeeded";
    public DateTime RanAt { get; set; }
    public string Method { get; set; } = string.Empty;
    public long? SizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public string? RestoredSha256 { get; set; }
    public string? Notes { get; set; }
}

public class RecordBackup_Handler : IRequestHandler<RecordBackup_Command, Result<BackupOverview>>
{
    private static readonly Regex Hex64 = new("^[0-9a-f]{64}$", RegexOptions.Compiled);
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public RecordBackup_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<BackupOverview>> Handle(RecordBackup_Command c, CancellationToken ct)
    {
        static Result<BackupOverview> Fail(string m, string code = AdminErrors.Invalid) => Result<BackupOverview>.Failure(m, code);
        if (!AdminAccess.IsOwner(_user)) return Fail("Only the owner can record backup results.", AdminErrors.Forbidden);
        if (c.Kind is not ("Backup" or "RestoreTest")) return Fail("Record a Backup or a RestoreTest.");
        if (c.Outcome is not ("Succeeded" or "Failed")) return Fail("The outcome is Succeeded or Failed.");
        var now = DateTime.UtcNow;
        var ranAt = c.RanAt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(c.RanAt, DateTimeKind.Utc) : c.RanAt.ToUniversalTime();
        if (ranAt == default || ranAt > now.AddMinutes(5) || ranAt < now.AddDays(-366))
            return Fail("Enter when it ran (within the last year, not in the future).");
        var method = (c.Method ?? "").Trim();
        if (method.Length is 0 or > 120) return Fail("Say how it was done (for example the backup script), up to 120 characters.");
        var sha = string.IsNullOrWhiteSpace(c.Sha256) ? null : c.Sha256.Trim().ToLowerInvariant();
        var restored = string.IsNullOrWhiteSpace(c.RestoredSha256) ? null : c.RestoredSha256.Trim().ToLowerInvariant();
        if (sha is not null && !Hex64.IsMatch(sha)) return Fail("The SHA-256 must be 64 letters and digits (0-9, a-f), as the script prints it.");
        if (restored is not null && !Hex64.IsMatch(restored)) return Fail("The restored backup's SHA-256 must be 64 letters and digits (0-9, a-f).");
        if (c.SizeBytes is < 0) return Fail("The size cannot be negative.");
        var notes = string.IsNullOrWhiteSpace(c.Notes) ? null : c.Notes.Trim();
        if (notes is { Length: > 500 }) return Fail("Keep the note under 500 characters.");

        var tenantId = _tenant.TenantId;
        if (c.Kind == "Backup" && c.Outcome == "Succeeded" && sha is null)
            return Fail("A successful backup needs its SHA-256, so a restore test can be tied to it.");
        if (c.Kind == "RestoreTest")
        {
            if (restored is null) return Fail("Say which backup was restored (its SHA-256).");
            var known = await _db.BackupRecords.AsNoTracking()
                .AnyAsync(r => r.TenantId == tenantId && r.Kind == "Backup" && r.Outcome == "Succeeded" && r.Sha256 == restored, ct);
            if (!known) return Fail("That backup is not recorded as a successful backup. Record the backup first.");
        }

        var record = new BackupRecord
        {
            TenantId = tenantId, Kind = c.Kind, Outcome = c.Outcome, RanAt = ranAt, Method = method,
            SizeBytes = c.Kind == "Backup" ? c.SizeBytes : null, Sha256 = c.Kind == "Backup" ? sha : null,
            RestoredSha256 = c.Kind == "RestoreTest" ? restored : null, Notes = notes,
            RecordedByUserId = _user.UserId, RecordedAt = now, CreatedAt = now,
        };
        _db.BackupRecords.Add(record);
        _audit.LogInTransaction(AuditAction.BackupEvidenceRecorded, "BackupRecord",
            $"{(c.Kind == "Backup" ? "Backup" : "Restore test")} {c.Outcome.ToLowerInvariant()} at {ranAt:yyyy-MM-dd HH:mm} UTC recorded ({method}).", record.Id);
        await _db.SaveChangesAsync(ct);
        return await new GetBackupOverview_Handler(_db, _tenant, _user).Handle(new GetBackupOverview_Query(), ct);
    }
}

// =================================================================================================================
// Redacted diagnostic export
// =================================================================================================================

public class DiagnosticReport
{
    public DateTime GeneratedAt { get; set; }
    public string AppVersion { get; set; } = string.Empty;
    public string Environment { get; set; } = string.Empty;
    public string Runtime { get; set; } = string.Empty;
    public DiagnosticDatabase Database { get; set; } = new();
    public Dictionary<string, int> Counts { get; set; } = new();
    public List<DiagnosticFailure> RecentFailures { get; set; } = new();
    public int PendingOperationsOlderThan15Minutes { get; set; }
    public List<DiagnosticBulkJob> RecentBulkJobs { get; set; } = new();
    public BackupStatus Backup { get; set; } = new();
    public List<DiagnosticSetting> Settings { get; set; } = new();
    public List<string> Redaction { get; set; } = new();
}

public class DiagnosticDatabase
{
    public bool Reachable { get; set; }
    public int AppliedMigrations { get; set; }
    public string LastMigration { get; set; } = string.Empty;
    public int PendingMigrations { get; set; }
}

public class DiagnosticFailure
{
    public string OperationType { get; set; } = string.Empty;
    public string ErrorCode { get; set; } = string.Empty;
    public int? HttpStatus { get; set; }
    public int Count { get; set; }
    public DateTime LastAt { get; set; }
}

public class DiagnosticBulkJob
{
    public string Kind { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public int DurationMs { get; set; }
    public int TotalRows { get; set; }
    public int RejectedRows { get; set; }
}

public class DiagnosticSetting
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
}

public class ExportDiagnostics_Query : IRequest<Result<DiagnosticReport>>
{
    public string AppVersion { get; set; } = string.Empty;
    public string Environment { get; set; } = string.Empty;
}

public class ExportDiagnostics_Handler : IRequestHandler<ExportDiagnostics_Query, Result<DiagnosticReport>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public ExportDiagnostics_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<DiagnosticReport>> Handle(ExportDiagnostics_Query q, CancellationToken ct)
    {
        if (!AdminAccess.IsOwner(_user))
        {
            await _audit.LogAsync(AuditAction.DiagnosticDenied, "Diagnostics", "Diagnostic export refused: only the owner may export diagnostics.", null, ct);
            return Result<DiagnosticReport>.Failure("Only the owner can export diagnostics.", AdminErrors.Forbidden);
        }
        var tenantId = _tenant.TenantId;
        var now = DateTime.UtcNow;
        var report = new DiagnosticReport
        {
            GeneratedAt = now,
            AppVersion = Redactor.Clean(q.AppVersion),
            Environment = Redactor.Clean(q.Environment),
            Runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
        };

        try
        {
            var applied = (await _db.Database.GetAppliedMigrationsAsync(ct)).ToList();
            var pending = (await _db.Database.GetPendingMigrationsAsync(ct)).ToList();
            report.Database = new DiagnosticDatabase
            {
                Reachable = true, AppliedMigrations = applied.Count, LastMigration = applied.LastOrDefault() ?? string.Empty, PendingMigrations = pending.Count,
            };
        }
        catch (Exception)
        {
            report.Database = new DiagnosticDatabase { Reachable = false };   // the error text itself is not exported
        }

        var weekAgo = now.AddDays(-7);
        report.Counts["shops"] = await _db.Shops.AsNoTracking().CountAsync(s => s.TenantId == tenantId && s.IsActive, ct);
        report.Counts["counters"] = await _db.Counters.AsNoTracking().CountAsync(c => c.TenantId == tenantId && c.IsActive, ct);
        report.Counts["activeUsers"] = await _db.Users.AsNoTracking().CountAsync(u => u.TenantId == tenantId && u.IsActive, ct);
        report.Counts["activeProducts"] = await _db.Products.AsNoTracking().CountAsync(p => p.TenantId == tenantId && p.IsActive, ct);
        report.Counts["billsLast7Days"] = await _db.Sales.AsNoTracking().CountAsync(s => s.TenantId == tenantId && s.CreatedAt >= weekAgo, ct);
        report.Counts["openShifts"] = await _db.Shifts.AsNoTracking().CountAsync(s => s.TenantId == tenantId && s.Status == ShiftStatus.Open, ct);

        // Failure codes only (never the message text, which may hold names or numbers).
        var failures = await _db.OperationAttempts.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.Status == OperationAttemptStatus.Failed && a.LastAttemptAt >= weekAgo)
            .GroupBy(a => new { a.OperationType, a.ErrorCode, a.HttpStatus })
            .Select(g => new { g.Key.OperationType, g.Key.ErrorCode, g.Key.HttpStatus, Count = g.Count(), LastAt = g.Max(x => x.LastAttemptAt) })
            .OrderByDescending(x => x.Count).Take(50).ToListAsync(ct);
        report.RecentFailures = failures.Select(f => new DiagnosticFailure
        {
            OperationType = Redactor.Clean(f.OperationType), ErrorCode = Redactor.Clean(f.ErrorCode ?? "unknown"), HttpStatus = f.HttpStatus, Count = f.Count, LastAt = f.LastAt,
        }).ToList();
        var stale = now.AddMinutes(-15);
        report.PendingOperationsOlderThan15Minutes = await _db.OperationAttempts.AsNoTracking()
            .CountAsync(a => a.TenantId == tenantId && a.Status == OperationAttemptStatus.Pending && a.LastAttemptAt < stale, ct);

        report.RecentBulkJobs = await _db.BulkJobs.AsNoTracking().Where(j => j.TenantId == tenantId)
            .OrderByDescending(j => j.StartedAt).Take(10)
            .Select(j => new DiagnosticBulkJob { Kind = j.Kind, Status = j.Status, StartedAt = j.StartedAt, DurationMs = j.DurationMs, TotalRows = j.TotalRows, RejectedRows = j.RejectedRows })
            .ToListAsync(ct);

        var records = await BackupStatusCalculator.RecordsAsync(_db, tenantId, 500, ct);
        var (frequency, retention) = await BackupStatusCalculator.PolicyAsync(_db, tenantId, ct);
        report.Backup = BackupStatusCalculator.Compute(records, frequency, retention, now);

        // Settings at group level: choices, numbers and switches as set; text settings only as "set" / "not set".
        var stored = await _db.ConfigurationValues.AsNoTracking()
            .Where(v => v.TenantId == tenantId && v.IsCurrent && v.Level == ConfigLevel.Group)
            .Select(v => new { v.Key, v.Value }).ToListAsync(ct);
        foreach (var d in SettingRegistry.Default.All.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var hit = stored.FirstOrDefault(v => v.Key == d.Key);
            var value = hit?.Value ?? d.DefaultValue;
            string shown = d.IsSecret ? "***"
                : d.Type == SettingType.Text ? (string.IsNullOrEmpty(value) ? "(not set)" : "(set)")
                : Redactor.Clean(value);
            report.Settings.Add(new DiagnosticSetting { Key = d.Key, Value = shown, Source = hit is null ? "Platform default" : "Group" });
        }
        var overrides = await _db.ConfigurationValues.AsNoTracking()
            .CountAsync(v => v.TenantId == tenantId && v.IsCurrent && v.Level != ConfigLevel.Group, ct);
        report.Settings.Add(new DiagnosticSetting { Key = "(entity / shop / counter / user values)", Value = overrides.ToString(System.Globalization.CultureInfo.InvariantCulture), Source = "Count only" });

        report.Redaction.Add("No names, e-mails, phone numbers, GSTINs, UPI IDs, addresses, amounts, notes or error messages are included.");
        report.Redaction.Add("Text settings show only whether they are set; secret settings show ***.");
        report.Redaction.Add("Every text value was passed through the redactor (e-mail, UPI ID, GSTIN, phone, long numbers, tokens, connection-string parts).");

        await _audit.LogAsync(AuditAction.DiagnosticExported, "Diagnostics", "Redacted diagnostic file exported.", null, ct);
        return Result<DiagnosticReport>.Success(report);
    }
}
