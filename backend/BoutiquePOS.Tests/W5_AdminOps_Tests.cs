using System.Text.Json;
using BoutiquePOS.Application.Features.Admin;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Operations;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W5 slice 6 (W5-07; NR-22; ADM-18, OPS-18, OPS-20).
//   - Backup status comes only from recorded evidence: no record = no evidence; a policy is only applied when the owner
//     set one; recovery is "verified" only when a restore test of the latest good backup was recorded as succeeded;
//     a restore test must name a recorded backup; only the owner records or sees it.
//   - The diagnostic export has no names, e-mails, phones, UPI IDs or error messages (codes only); text settings show
//     only "set"; a refused export (manager) and every export are in the audit log.
// All names, numbers and checksums are SYNTHETIC.
public class W5_AdminOps_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class Audit : IAuditLogService
    {
        public List<AuditAction> Actions { get; } = new();
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) => Actions.Add(action);
    }

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static readonly string ShaOld = new('a', 64);
    private static readonly string ShaNew = new('b', 64);

    [Fact]
    public void Status_is_worked_out_from_the_records_only()
    {
        var now = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        BackupRecordItem B(string outcome, double hoursAgo, string? sha) => new() { Kind = "Backup", Outcome = outcome, RanAt = now.AddHours(-hoursAgo), Sha256 = sha };
        BackupRecordItem R(double hoursAgo, string sha) => new() { Kind = "RestoreTest", Outcome = "Succeeded", RanAt = now.AddHours(-hoursAgo), RestoredSha256 = sha };

        var none = BackupStatusCalculator.Compute(new List<BackupRecordItem>(), "daily", 30, now);
        Assert.Equal(("NoEvidence", "None"), (none.State, none.Restore));
        var noPolicy = BackupStatusCalculator.Compute(new[] { B("Succeeded", 100, ShaOld) }, "not_set", 0, now);
        Assert.Equal("NoPolicy", noPolicy.State);                                   // no policy: never "overdue"
        Assert.Equal("Overdue", BackupStatusCalculator.Compute(new[] { B("Succeeded", 30, ShaOld) }, "daily", 30, now).State);
        Assert.Equal("OnSchedule", BackupStatusCalculator.Compute(new[] { B("Succeeded", 30, ShaOld) }, "weekly", 30, now).State);
        var failedLater = BackupStatusCalculator.Compute(new[] { B("Succeeded", 30, ShaOld), B("Failed", 2, null) }, "daily", 30, now);
        Assert.True(failedLater.FailedSinceLastSuccess);
        Assert.Equal("Verified", BackupStatusCalculator.Compute(new[] { B("Succeeded", 30, ShaOld), R(20, ShaOld) }, "daily", 30, now).Restore);
        Assert.Equal("OlderOnly", BackupStatusCalculator.Compute(new[] { B("Succeeded", 30, ShaOld), R(20, ShaOld), B("Succeeded", 1, ShaNew) }, "daily", 30, now).Restore);
    }

    [Fact]
    public void Redactor_removes_personal_data_and_secrets()
    {
        var dirty = "Host=db-internal;Password=s3cret user demo.owner@example.com paid shop@okaxis 98765 43210 +919876543210 gstin 32ABCDE1234F1Z5 token eyJhbGciOi.eyJzdWIiOi.sig 123456789012";
        var clean = Redactor.Clean(dirty);
        foreach (var leak in new[] { "s3cret", "db-internal", "demo.owner@example.com", "shop@okaxis", "98765 43210", "9876543210", "32ABCDE1234F1Z5", "eyJhbGciOi", "123456789012" })
            Assert.DoesNotContain(leak, clean);
        Assert.Contains("[email]", clean);
        Assert.Contains("[gstin]", clean);
    }

    [PostgreSqlC1Fact]
    public async Task Backup_evidence_and_the_diagnostic_export_follow_who_may_see_what()
    {
        var options = Options();
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, "w5-6-admin-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), nameof(UserRole.BoutiqueOwner));
        var manager = new As(Guid.NewGuid(), nameof(UserRole.StoreManager));
        await using (var seed = new BoutiqueDbContext(options, tenant))
        {
            seed.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"synthetic.owner.{tid:N}@example.com", PasswordHash = "x", FullName = "Synthetic Owner Name", Role = UserRole.BoutiqueOwner, IsActive = true });
            seed.Users.Add(new User { Id = manager.UserId, TenantId = tid, Email = $"synthetic.manager.{tid:N}@example.com", PasswordHash = "x", FullName = "Synthetic Manager Name", Role = UserRole.StoreManager, IsActive = true });
            seed.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "payments.upi_payee_vpa", Level = ConfigLevel.Group, ScopeId = Guid.Empty, Value = "syntheticshop@okaxis", Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
            seed.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "payments.upi_payee_name", Level = ConfigLevel.Group, ScopeId = Guid.Empty, Value = "Synthetic Payee Name", Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
            seed.OperationAttempts.Add(new OperationAttempt
            {
                TenantId = tid, OperationKey = "w5-6-op-" + tid.ToString("N")[..8], OperationType = "CompleteSale", Status = OperationAttemptStatus.Failed,
                UserId = owner.UserId, StartedAt = DateTime.UtcNow, LastAttemptAt = DateTime.UtcNow, FinishedAt = DateTime.UtcNow, AttemptCount = 1,
                HttpStatus = 400, ErrorCode = "validation_failed", ErrorMessage = "Customer Synthetic Buyer 9876543210 synthetic.buyer@example.com",
            });
            await seed.SaveChangesAsync();
        }
        await using var db = new BoutiqueDbContext(options, tenant);
        var audit = new Audit();
        Task<BoutiquePOS.Application.Common.Result<BackupOverview>> Record(As who, string kind, string outcome, double hoursAgo, string? sha = null, string? restored = null)
        {
            db.ChangeTracker.Clear();
            return new RecordBackup_Handler(db, tenant, who, audit).Handle(new RecordBackup_Command
            {
                Kind = kind, Outcome = outcome, RanAt = DateTime.UtcNow.AddHours(-hoursAgo), Method = "Backup-BoutiquePOS.ps1 (pg_dump)",
                SizeBytes = kind == "Backup" ? 123456 : null, Sha256 = sha, RestoredSha256 = restored,
            }, default);
        }

        // Nothing recorded yet: no evidence, recovery not verified.
        db.ChangeTracker.Clear();
        var empty = await new GetBackupOverview_Handler(db, tenant, owner).Handle(new GetBackupOverview_Query(), default);
        Assert.Equal(("NoEvidence", "None", "not_set"), (empty.Data!.Status.State, empty.Data.Status.Restore, empty.Data.Status.Frequency));

        // Only the owner records or sees backup evidence.
        Assert.Equal(AdminErrors.Forbidden, (await Record(manager, "Backup", "Succeeded", 1, ShaOld)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(AdminErrors.Forbidden, (await new GetBackupOverview_Handler(db, tenant, manager).Handle(new GetBackupOverview_Query(), default)).Code);

        // A good backup needs its checksum; a restore test must name a recorded good backup.
        Assert.Equal(AdminErrors.Invalid, (await Record(owner, "Backup", "Succeeded", 3)).Code);
        Assert.True((await Record(owner, "Backup", "Failed", 4)).IsSuccess);
        var ok = await Record(owner, "Backup", "Succeeded", 3, ShaOld);
        Assert.True(ok.IsSuccess, ok.Error);
        Assert.Equal(("NoPolicy", "None", false), (ok.Data!.Status.State, ok.Data.Status.Restore, ok.Data.Status.FailedSinceLastSuccess));
        Assert.Equal(AdminErrors.Invalid, (await Record(owner, "RestoreTest", "Succeeded", 2, restored: ShaNew)).Code);
        var restored = await Record(owner, "RestoreTest", "Succeeded", 2, restored: ShaOld);
        Assert.Equal("Verified", restored.Data!.Status.Restore);
        Assert.Equal(AdminErrors.Invalid, (await Record(owner, "Backup", "Succeeded", -1, ShaNew)).Code);   // in the future

        // A newer backup is not restore-tested yet; with a daily policy it is on schedule.
        db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "backup.frequency", Level = ConfigLevel.Group, ScopeId = Guid.Empty, Value = "daily", Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
        await db.SaveChangesAsync();
        var newer = await Record(owner, "Backup", "Succeeded", 1, ShaNew);
        Assert.Equal(("OnSchedule", "OlderOnly", 4), (newer.Data!.Status.State, newer.Data.Status.Restore, newer.Data.Records.Count));
        Assert.Equal(4, audit.Actions.Count(a => a == AuditAction.BackupEvidenceRecorded));   // the refused and invalid ones are not recorded

        // Diagnostics: a manager is refused and the refusal is recorded; the owner gets a file without personal data.
        audit.Actions.Clear();
        db.ChangeTracker.Clear();
        var denied = await new ExportDiagnostics_Handler(db, tenant, manager, audit).Handle(new ExportDiagnostics_Query { AppVersion = "1.0.0", Environment = "Testing" }, default);
        Assert.Equal(AdminErrors.Forbidden, denied.Code);
        Assert.Equal(new[] { AuditAction.DiagnosticDenied }, audit.Actions);
        audit.Actions.Clear();
        db.ChangeTracker.Clear();
        var report = await new ExportDiagnostics_Handler(db, tenant, owner, audit).Handle(new ExportDiagnostics_Query { AppVersion = "1.0.0+synthetic", Environment = "Testing" }, default);
        Assert.True(report.IsSuccess, report.Error);
        Assert.Equal(new[] { AuditAction.DiagnosticExported }, audit.Actions);
        var json = JsonSerializer.Serialize(report.Data);
        foreach (var leak in new[] { "Synthetic Owner Name", "Synthetic Manager Name", "@example.com", "syntheticshop@okaxis", "Synthetic Payee Name", "Synthetic Buyer", "9876543210" })
            Assert.DoesNotContain(leak, json);
        Assert.True(report.Data!.Database.Reachable);
        Assert.True(report.Data.Database.AppliedMigrations > 70);
        Assert.Equal(2, report.Data.Counts["activeUsers"]);
        var failure = Assert.Single(report.Data.RecentFailures);
        Assert.Equal(("CompleteSale", "validation_failed", 1), (failure.OperationType, failure.ErrorCode, failure.Count));
        Assert.Equal("(set)", report.Data.Settings.Single(s => s.Key == "payments.upi_payee_vpa").Value);
        Assert.Equal(("daily", "Group"), (report.Data.Settings.Single(s => s.Key == "backup.frequency").Value, report.Data.Settings.Single(s => s.Key == "backup.frequency").Source));
        Assert.Equal("OlderOnly", report.Data.Backup.Restore);
    }
}
