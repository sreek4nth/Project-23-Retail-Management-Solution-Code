using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Admin;

/// <summary>
/// W5 slice 6 (W5-07; ADM-18, OPS-18): one piece of backup evidence - a backup run or a restore test - as reported by
/// the person who ran it (for example from the backup script's output). The backup status is worked out only from
/// these records; nothing is assumed. A record is never changed; a correction is a new record.
/// </summary>
public class BackupRecord : TenantAwareEntity
{
    public string Kind { get; set; } = string.Empty;          // Backup | RestoreTest
    public string Outcome { get; set; } = string.Empty;       // Succeeded | Failed
    public DateTime RanAt { get; set; }                       // when the backup / restore test ran (UTC)
    public string Method { get; set; } = string.Empty;        // e.g. "Backup-BoutiquePOS.ps1 (pg_dump)"
    public long? SizeBytes { get; set; }
    public string? Sha256 { get; set; }                       // checksum of the backup file, as printed by the script
    /// <summary>For a restore test: the backup it restored (by its checksum).</summary>
    public string? RestoredSha256 { get; set; }
    public string? Notes { get; set; }
    public Guid RecordedByUserId { get; set; }
    public DateTime RecordedAt { get; set; }
}
