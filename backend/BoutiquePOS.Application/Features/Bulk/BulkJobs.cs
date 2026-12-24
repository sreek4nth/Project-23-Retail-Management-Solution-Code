using System.Diagnostics;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Catalog.Export;
using BoutiquePOS.Application.Features.Catalog.Import;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Bulk;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Bulk;

// ---------------------------------------------------------------------------------------------------------------
// W5 slice 4 (W5-04; NR-24; ADM-17): catalog import and export run as bounded jobs with a receipt.
//   - Import: the rows are checked again (schema and the existing catalog), the job is limited by the setting
//     bulk.max_import_rows (default 5000, today's limit), and opening stock may only be imported by a user who manages
//     stock at the main shop (or the owner). Rows that are not imported are kept in the job's rejection log with the
//     reason, downloadable as a safe CSV (formula-like text neutralised).
//   - One result: an import sent again with the same Idempotency-Key returns the first receipt; nothing is imported
//     twice (rows already in the catalog are "already imported" anyway).
//   - Backpressure: one bulk job at a time per business. A second import or export while one is running is refused at
//     once ("busy, try again") instead of queuing behind it. Billing never takes this lock, so it is not slowed or
//     blocked by a job; each job records how long it took.
//   - Export: cost is left out for users who may not see cost; a manager's stock column covers only their shops.
//   - A failed import changes nothing and is recorded as Failed with its reason.
// ---------------------------------------------------------------------------------------------------------------

public static class BulkErrors
{
    public const string Busy = "bulk_busy";
    public const string Forbidden = "bulk_forbidden";
    public const string Invalid = "bulk_invalid";
    public const string NotFound = "bulk_not_found";
}

public static class BulkJobKinds
{
    public const string CatalogImport = "CatalogImport";
    public const string CatalogExport = "CatalogExport";
}

public class BulkRejection
{
    public int RowNumber { get; set; }
    public string? Sku { get; set; }
    public string? ProductCode { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class BulkJobItem
{
    public Guid JobId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string RequestedBy { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime FinishedAt { get; set; }
    public int DurationMs { get; set; }
    public int TotalRows { get; set; }
    public int ImportedRows { get; set; }
    public int AlreadyImportedRows { get; set; }
    public int ConflictRows { get; set; }
    public int RejectedRows { get; set; }
    public int ExportedRows { get; set; }
    public string? FileName { get; set; }
    public string ScopeLabel { get; set; } = string.Empty;
    public string? Error { get; set; }
}

public class BulkJobDetail : BulkJobItem
{
    public List<BulkRejection> Rejections { get; set; } = new();
}

internal static class BulkGate
{
    /// <summary>Takes the business's bulk-job lock for this transaction, or returns false at once if a job holds it.</summary>
    public static async Task<bool> TryEnterAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var key = $"bulkjob:{tenantId}";
        return await db.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({key}, 0)) AS \"Value\"")
            .SingleAsync(ct);
    }

    public const string BusyMessage = "Another import or export is running for this business. Try again in a minute.";

    public static BulkJobItem Item(BulkJob j, string requestedBy) => Fill(new BulkJobItem(), j, requestedBy);

    public static T Fill<T>(T item, BulkJob j, string requestedBy) where T : BulkJobItem
    {
        item.JobId = j.Id; item.Kind = j.Kind; item.Status = j.Status; item.RequestedBy = requestedBy;
        item.StartedAt = j.StartedAt; item.FinishedAt = j.FinishedAt; item.DurationMs = j.DurationMs;
        item.TotalRows = j.TotalRows; item.ImportedRows = j.ImportedRows; item.AlreadyImportedRows = j.AlreadyImportedRows;
        item.ConflictRows = j.ConflictRows; item.RejectedRows = j.RejectedRows; item.ExportedRows = j.ExportedRows;
        item.FileName = j.FileName; item.ScopeLabel = j.ScopeLabel; item.Error = j.Error;
        return item;
    }
}

// =================================================================================================================
// Catalog import job
// =================================================================================================================

public class RunCatalogImport_Command : IRequest<Result<CatalogImportJob_Response>>
{
    public Guid PreviewBatchId { get; set; }
    public string BatchHash { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public List<ImportRowInput> Rows { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

/// <summary>The C3 commit result plus the job receipt.</summary>
public class CatalogImportJob_Response : ImportCommit_Response
{
    public Guid JobId { get; set; }
    public int DurationMs { get; set; }
    public int RejectedRows { get; set; }
}

public class RunCatalogImport_Handler : IRequestHandler<RunCatalogImport_Command, Result<CatalogImportJob_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public RunCatalogImport_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<CatalogImportJob_Response>> Handle(RunCatalogImport_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<CatalogImportJob_Response> Fail(string m, string code) => Result<CatalogImportJob_Response>.Failure(m, code);
        if (!RoleNames.IsManagerOrAbove(_user.Role)) return Fail("Only an owner or a manager can import the catalog.", BulkErrors.Forbidden);
        if (c.PreviewBatchId == Guid.Empty || string.IsNullOrWhiteSpace(c.BatchHash)) return Fail("Preview the file before importing it.", BulkErrors.Invalid);
        if (c.Rows.Count == 0) return Fail("At least one row is required.", BulkErrors.Invalid);
        var maxRows = int.Parse(await ShopSettings.ValueAsync(_db, tenantId, null, "bulk.max_import_rows", ct), System.Globalization.CultureInfo.InvariantCulture);
        if (c.Rows.Count > maxRows) return Fail($"One import may have at most {maxRows} rows. Split the file.", BulkErrors.Invalid);
        if (c.Rows.Select(r => r.RowNumber).Distinct().Count() != c.Rows.Count) return Fail("Each row needs its own row number.", BulkErrors.Invalid);

        var started = DateTime.UtcNow;
        var clock = Stopwatch.StartNew();
        var preview = await new ImportPreview_Handler(_db, _tenant).Handle(new ImportPreview_Query { Rows = c.Rows }, ct);
        if (!preview.IsSuccess || preview.Data is null) return Fail(preview.Error ?? "The rows could not be checked.", BulkErrors.Invalid);

        // Scope: opening stock of NEW items goes to the main shop, so only someone who manages stock there may import it.
        // (For items already in the catalog the stock column is ignored, so a re-imported export is not affected.)
        var stockByRow = c.Rows.ToDictionary(r => r.RowNumber, r => r.StockQuantity ?? 0m);
        var newStock = preview.Data.Rows.Any(p => p.Status == ImportRowStatus.Valid && stockByRow.TryGetValue(p.RowNumber, out var q) && q > 0m);
        if (newStock && !ShopScopeService.IsGroupWideRole(_user.Role))
        {
            var main = await FinanceBooks.MainAsync(_db, tenantId, ct);
            if (main.ShopId is Guid mainShop
                && !await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, mainShop, ShopCapability.ManageStock, ct))
                return Fail("Opening stock goes to the main shop. Only the owner or someone who manages stock there can import it. Remove the stock column or ask the owner.", BulkErrors.Forbidden);
        }

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<CatalogImportJob_Response>(
            _db, tenantId, c.OperationKey, OperationJournal.CatalogImport, OperationClaim.Fingerprint(c), ct);
        if (claimError is not null) return Fail(claimError, OperationClaim.KeyConflict);
        if (replay) return Result<CatalogImportJob_Response>.Success(stored!);
        if (!await BulkGate.TryEnterAsync(_db, tenantId, ct)) return Fail(BulkGate.BusyMessage, BulkErrors.Busy);

        var commit = await new ImportCommit_Handler(_db, _tenant, _user).Handle(new ImportCommit_Command
        {
            PreviewBatchId = c.PreviewBatchId, BatchHash = c.BatchHash, Rows = c.Rows,
        }, ct);
        if (!commit.IsSuccess || commit.Data is null)
        {
            // Nothing of the import is kept; the failure itself is recorded.
            if (tx is not null) await tx.RollbackAsync(ct);
            if (_db is DbContext context) context.ChangeTracker.Clear();
            var failed = NewJob(c, started, clock, "Failed");
            failed.TotalRows = c.Rows.Count;
            failed.Error = Trim(commit.Error ?? "The import failed.", 500);
            _db.BulkJobs.Add(failed);
            await _db.SaveChangesAsync(ct);
            return Fail(commit.Error ?? "The import failed.", commit.Code ?? BulkErrors.Invalid);
        }

        var byRow = c.Rows.ToDictionary(r => r.RowNumber);
        var rejections = new List<BulkRejection>();
        foreach (var p in preview.Data.Rows.Where(r => r.Status is ImportRowStatus.Invalid or ImportRowStatus.DuplicateInFile).OrderBy(r => r.RowNumber))
        {
            byRow.TryGetValue(p.RowNumber, out var row);
            rejections.Add(new BulkRejection
            {
                RowNumber = p.RowNumber, Sku = row?.Sku?.Trim(), ProductCode = row?.ProductCode?.Trim(),
                Reason = Trim(p.Errors.Count > 0 ? string.Join(" ", p.Errors) : "Not valid.", 500),
            });
        }
        foreach (var r in commit.Data.Rows.Where(r => r.Outcome == ImportCommitOutcome.Conflict).OrderBy(r => r.RowNumber))
            rejections.Add(new BulkRejection
            {
                RowNumber = r.RowNumber, Sku = r.Sku, ProductCode = r.ProductCode,
                Reason = Trim("Differs from the saved item, not changed: " + string.Join(", ", r.Notes), 500),
            });
        rejections = rejections.OrderBy(r => r.RowNumber).ToList();

        var job = NewJob(c, started, clock, "Completed");
        job.TotalRows = commit.Data.TotalRows;
        job.ImportedRows = commit.Data.ImportedRows;
        job.AlreadyImportedRows = commit.Data.AlreadyImportedRows;
        job.ConflictRows = commit.Data.ConflictRows;
        job.RejectedRows = rejections.Count;
        job.RejectionsJson = JsonSerializer.Serialize(rejections);
        _db.BulkJobs.Add(job);
        _audit.LogInTransaction(AuditAction.BulkJobRun, "BulkJob",
            $"Catalog import{(c.FileName is null ? "" : $" {Trim(c.FileName, 80)}")}: {job.ImportedRows} imported, {job.AlreadyImportedRows} already there, {job.RejectedRows} not imported ({job.DurationMs} ms).", job.Id);
        await _db.SaveChangesAsync(ct);

        var response = new CatalogImportJob_Response
        {
            PreviewBatchId = commit.Data.PreviewBatchId, TotalRows = commit.Data.TotalRows, ImportedRows = commit.Data.ImportedRows,
            AlreadyImportedRows = commit.Data.AlreadyImportedRows, SkippedInvalidRows = commit.Data.SkippedInvalidRows,
            ConflictRows = commit.Data.ConflictRows, Rows = commit.Data.Rows,
            JobId = job.Id, DurationMs = job.DurationMs, RejectedRows = job.RejectedRows,
        };
        await OperationClaim.StoreAsync(_db, tenantId, c.OperationKey, response, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<CatalogImportJob_Response>.Success(response);
    }

    private BulkJob NewJob(RunCatalogImport_Command c, DateTime started, Stopwatch clock, string status)
    {
        var now = DateTime.UtcNow;
        return new BulkJob
        {
            TenantId = _tenant.TenantId, Kind = BulkJobKinds.CatalogImport, Status = status, RequestedByUserId = _user.UserId,
            StartedAt = started, FinishedAt = now, CreatedAt = now, DurationMs = (int)Math.Min(int.MaxValue, clock.ElapsedMilliseconds),
            PreviewBatchId = c.PreviewBatchId, FileName = c.FileName is null ? null : Trim(c.FileName, 200),
            OperationKey = c.OperationKey is null ? null : Trim(c.OperationKey, 64), ScopeLabel = "Whole catalog (products belong to the whole business)",
        };
    }

    internal static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
}

// =================================================================================================================
// Catalog export job
// =================================================================================================================

public class RunCatalogExport_Query : IRequest<Result<CatalogExportJob_Response>>
{
}

public class CatalogExportJob_Response
{
    public Guid JobId { get; set; }
    public string Csv { get; set; } = string.Empty;
    public int Rows { get; set; }
    public bool CostHidden { get; set; }
    public string ScopeLabel { get; set; } = string.Empty;
}

public class RunCatalogExport_Handler : IRequestHandler<RunCatalogExport_Query, Result<CatalogExportJob_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public RunCatalogExport_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<CatalogExportJob_Response>> Handle(RunCatalogExport_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<CatalogExportJob_Response>.Failure("Only an owner or a manager can export the catalog.", BulkErrors.Forbidden);

        var costVisible = await ShopScopeService.CanViewCostAsync(_db, tenantId, _user.UserId, _user.Role, ct);
        var visible = await ShopScopeService.VisibleShopIdsAsync(_db, tenantId, _user.UserId, _user.Role, ct);
        var anyShops = await _db.Shops.AsNoTracking().AnyAsync(s => s.TenantId == tenantId, ct);
        List<Guid>? stockShops = visible is null || !anyShops ? null : visible.ToList();
        string scope;
        if (stockShops is null) scope = "Whole business";
        else
        {
            var codes = await _db.Shops.AsNoTracking().Where(s => s.TenantId == tenantId && stockShops.Contains(s.Id))
                .OrderBy(s => s.Code).Select(s => s.Code).ToListAsync(ct);
            scope = codes.Count == 0 ? "No shop (stock left empty)" : "Stock of shops " + string.Join(", ", codes);
        }
        if (!costVisible) scope += "; cost left out";

        var started = DateTime.UtcNow;
        var clock = Stopwatch.StartNew();
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        if (!await BulkGate.TryEnterAsync(_db, tenantId, ct))
            return Result<CatalogExportJob_Response>.Failure(BulkGate.BusyMessage, BulkErrors.Busy);

        var query = new ExportMasterCsv_Query { HideCost = !costVisible, StockShopIds = stockShops };
        var csv = await new ExportMasterCsv_Handler(_db, _tenant).Handle(query, ct);
        if (!csv.IsSuccess || csv.Data is null)
            return Result<CatalogExportJob_Response>.Failure(csv.Error ?? "The export failed.", BulkErrors.Invalid);

        var now = DateTime.UtcNow;
        var job = new BulkJob
        {
            TenantId = tenantId, Kind = BulkJobKinds.CatalogExport, Status = "Completed", RequestedByUserId = _user.UserId,
            StartedAt = started, FinishedAt = now, CreatedAt = now, DurationMs = (int)Math.Min(int.MaxValue, clock.ElapsedMilliseconds),
            TotalRows = query.RowCount, ExportedRows = query.RowCount, ScopeLabel = RunCatalogImport_Handler.Trim(scope, 300),
            FileName = $"catalog-master-export-{now:yyyyMMdd-HHmmss}.csv",
        };
        _db.BulkJobs.Add(job);
        _audit.LogInTransaction(AuditAction.BulkJobRun, "BulkJob", $"Catalog export: {job.ExportedRows} rows ({job.ScopeLabel}; {job.DurationMs} ms).", job.Id);
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<CatalogExportJob_Response>.Success(new CatalogExportJob_Response
        {
            JobId = job.Id, Csv = csv.Data, Rows = query.RowCount, CostHidden = !costVisible, ScopeLabel = job.ScopeLabel,
        });
    }
}

// =================================================================================================================
// Job receipts
// =================================================================================================================

public class ListBulkJobs_Query : IRequest<Result<List<BulkJobItem>>>
{
    public int Take { get; set; } = 50;
}

public class ListBulkJobs_Handler : IRequestHandler<ListBulkJobs_Query, Result<List<BulkJobItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public ListBulkJobs_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<List<BulkJobItem>>> Handle(ListBulkJobs_Query q, CancellationToken ct)
    {
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<List<BulkJobItem>>.Failure("Only an owner or a manager can see bulk jobs.", BulkErrors.Forbidden);
        var take = Math.Clamp(q.Take, 1, 200);
        var tenantId = _tenant.TenantId;
        // W6-1a: opening-data jobs (money and parties of the whole business) are for the owner only.
        var ownerView = ShopScopeService.IsGroupWideRole(_user.Role);
        var jobs = await _db.BulkJobs.AsNoTracking().Where(j => j.TenantId == tenantId && (ownerView || !j.Kind.StartsWith("Opening")))
            .OrderByDescending(j => j.StartedAt).ThenByDescending(j => j.Id).Take(take).ToListAsync(ct);
        var userIds = jobs.Select(j => j.RequestedByUserId).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return Result<List<BulkJobItem>>.Success(jobs.Select(j => BulkGate.Item(j, names.TryGetValue(j.RequestedByUserId, out var n) ? n : "")).ToList());
    }
}

public class GetBulkJob_Query : IRequest<Result<BulkJobDetail>>
{
    public Guid JobId { get; set; }
}

public class GetBulkJob_Handler : IRequestHandler<GetBulkJob_Query, Result<BulkJobDetail>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetBulkJob_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<BulkJobDetail>> Handle(GetBulkJob_Query q, CancellationToken ct)
    {
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<BulkJobDetail>.Failure("Only an owner or a manager can see bulk jobs.", BulkErrors.Forbidden);
        var tenantId = _tenant.TenantId;
        var job = await _db.BulkJobs.AsNoTracking().FirstOrDefaultAsync(j => j.TenantId == tenantId && j.Id == q.JobId, ct);
        if (job is null || (job.Kind.StartsWith("Opening") && !ShopScopeService.IsGroupWideRole(_user.Role)))
            return Result<BulkJobDetail>.Failure("Job not found.", BulkErrors.NotFound);
        var name = await _db.Users.AsNoTracking().Where(u => u.Id == job.RequestedByUserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        var detail = BulkGate.Fill(new BulkJobDetail(), job, name ?? "");
        detail.Rejections = JsonSerializer.Deserialize<List<BulkRejection>>(job.RejectionsJson) ?? new();
        return Result<BulkJobDetail>.Success(detail);
    }

    /// <summary>The rejection log as CSV rows (header first); the caller escapes it with CsvEscaper.</summary>
    public static IEnumerable<IEnumerable<string?>> RejectionRows(BulkJobDetail job)
    {
        yield return new string?[] { "row_number", "sku", "product_code", "reason" };
        foreach (var r in job.Rejections)
            yield return new string?[] { r.RowNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), r.Sku, r.ProductCode, r.Reason };
    }
}
