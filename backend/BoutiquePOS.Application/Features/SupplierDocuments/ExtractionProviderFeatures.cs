using System.Diagnostics;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Documents;
using BoutiquePOS.Domain.Entities.Documents;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierDocuments;

// W3 slice 9 (NR-13, NR-22; DOC-07..11, DOC-16, DOC-17; ENG-11; OPS-10; check W3-06): settings, connection
// test, usage log and the reading call for the OPTIONAL outside provider. Rules:
//   - Default OFF. Only adapters registered on the server AND allowed by its configuration can be chosen.
//   - Enabling is refused until a connection test passed with exactly the saved adapter, model and
//     credential reference, and until monthly call and cost limits are set. Changing any of the three
//     switches it off again.
//   - The credential is a reference to a server secret ("env:NAME"); the secret is never stored, returned
//     or logged. Error texts are redacted.
//   - Every call and every refusal is logged with duration, measured units and estimated cost.
//   - A provider only fills a new draft version for review. It never approves or posts. Manual entry,
//     PDF text and OCR keep working with the provider off.
public static class ProviderErrors
{
    public const string Invalid = "provider_invalid";
    public const string NotAllowed = "provider_not_allowed";
    public const string Off = "provider_off";
    public const string Limit = "provider_limit";
    public const string StaleVersion = "provider_settings_changed";
    public const string Failed = "provider_failed";
}

public class ProviderAdapterInfo
{
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public List<string> Models { get; set; } = new();
    public bool IsTestDouble { get; set; }
    public bool AllowedByServer { get; set; }
}

public class ProviderUsageItem
{
    public DateTime OccurredAt { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public string AdapterCode { get; set; } = string.Empty;
    public string? Model { get; set; }
    public int DurationMs { get; set; }
    public int InputUnits { get; set; }
    public int OutputUnits { get; set; }
    public decimal EstimatedCost { get; set; }
    public bool IsTestDouble { get; set; }
    public string? Error { get; set; }
    public Guid? SupplierDocumentId { get; set; }
}

public class ProviderSettingsDto
{
    public bool IsEnabled { get; set; }
    public string? AdapterCode { get; set; }
    public string? Model { get; set; }
    public string? CredentialReference { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxFileMb { get; set; } = 5;
    public int MaxPages { get; set; } = 5;
    public int MonthlyCallLimit { get; set; }
    public decimal MonthlyCostLimit { get; set; }
    public decimal EstimatedCostPerCall { get; set; }
    public List<Guid> AllowedSupplierIds { get; set; } = new();
    public int Version { get; set; }
    public bool ConnectionTestPassed { get; set; }   // for exactly the saved adapter, model and credential reference
    public DateTime? LastProbeOkAt { get; set; }
}

public class ProviderOverview
{
    public ProviderSettingsDto Settings { get; set; } = new();
    public List<ProviderAdapterInfo> Adapters { get; set; } = new();
    public int CallsThisMonth { get; set; }
    public decimal EstimatedCostThisMonth { get; set; }
    public List<ProviderUsageItem> RecentUsage { get; set; } = new();
    public string Note { get; set; } = string.Empty;
}

internal static class ProviderRules
{
    public static string Fingerprint(ExtractionProviderSetting s) => $"{s.AdapterCode}|{s.Model}|{s.CredentialReference}";

    public static List<Guid> Suppliers(ExtractionProviderSetting s) =>
        JsonSerializer.Deserialize<List<Guid>>(string.IsNullOrWhiteSpace(s.AllowedSupplierIdsJson) ? "[]" : s.AllowedSupplierIdsJson) ?? new List<Guid>();

    /// <summary>Start of the current month in India time, as UTC.</summary>
    public static DateTime MonthStartUtc()
    {
        var india = DateTime.UtcNow.AddHours(5.5);
        return new DateTime(india.Year, india.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-5.5);
    }

    public static async Task<ExtractionProviderSetting> GetOrCreateAsync(IAppDbContext db, Guid tenantId, Guid userId, bool forUpdate, CancellationToken ct)
    {
        var setting = forUpdate
            ? await db.ExtractionProviderSettings
                .FromSqlInterpolated($@"SELECT * FROM extraction_provider_settings WHERE ""TenantId"" = {tenantId} FOR UPDATE")
                .IgnoreQueryFilters().FirstOrDefaultAsync(ct)
            : await db.ExtractionProviderSettings.FirstOrDefaultAsync(s => s.TenantId == tenantId, ct);
        if (setting is not null) return setting;
        setting = new ExtractionProviderSetting { TenantId = tenantId, UpdatedByUserId = userId };
        db.ExtractionProviderSettings.Add(setting);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Created by someone else at the same time (one row per business).
            if (db is DbContext context) context.Entry(setting).State = EntityState.Detached;
            return await GetOrCreateAsync(db, tenantId, userId, forUpdate, ct);
        }
        return setting;
    }

    public static ProviderSettingsDto Dto(ExtractionProviderSetting s) => new()
    {
        IsEnabled = s.IsEnabled, AdapterCode = s.AdapterCode, Model = s.Model, CredentialReference = s.CredentialReference,
        TimeoutSeconds = s.TimeoutSeconds, MaxFileMb = s.MaxFileMb, MaxPages = s.MaxPages, MonthlyCallLimit = s.MonthlyCallLimit,
        MonthlyCostLimit = s.MonthlyCostLimit, EstimatedCostPerCall = s.EstimatedCostPerCall, AllowedSupplierIds = Suppliers(s),
        Version = s.Version, LastProbeOkAt = s.LastProbeOkAt,
        ConnectionTestPassed = s.LastProbeOkAt is not null && s.LastProbeFingerprint == Fingerprint(s),
    };

    public static void Log(IAppDbContext db, Guid tenantId, Guid userId, string adapter, string? model, string kind, string outcome,
        int durationMs, bool testDouble, string? error, Guid? documentId = null, int inputUnits = 0, int outputUnits = 0, decimal cost = 0m) =>
        db.ExtractionProviderUsages.Add(new ExtractionProviderUsage
        {
            TenantId = tenantId, UserId = userId, AdapterCode = adapter.Length <= 50 ? adapter : adapter[..50], Model = model, Kind = kind, Outcome = outcome,
            DurationMs = durationMs, IsTestDouble = testDouble, Error = error, SupplierDocumentId = documentId,
            InputUnits = inputUnits, OutputUnits = outputUnits, EstimatedCost = cost, OccurredAt = DateTime.UtcNow,
        });

    public static async Task<(int Calls, decimal Cost)> MonthUsageAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var from = MonthStartUtc();
        var rows = db.ExtractionProviderUsages.AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.Kind == "Extract" && u.Outcome != "Refused" && u.OccurredAt >= from);
        return (await rows.CountAsync(ct), await rows.SumAsync(u => u.EstimatedCost, ct));
    }

    /// <summary>Calls the adapter with a time limit. Any exception becomes a redacted failure.</summary>
    public static async Task<ProviderResult> CallAsync(Func<CancellationToken, Task<ProviderResult>> call, TimeSpan timeout, string? secret, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            var result = await call(limit.Token).WaitAsync(timeout, ct);
            return result.Success ? result : ProviderResult.Failed(CredentialReference.Redact(result.Error ?? "The provider did not succeed.", secret));
        }
        catch (Exception e) when (e is TimeoutException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return ProviderResult.Failed($"No answer within {timeout.TotalSeconds:0} seconds.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return ProviderResult.Failed(CredentialReference.Redact("The provider call failed (" + e.GetType().Name + "): " + e.Message, secret));
        }
    }
}

// ── Overview ───────────────────────────────────────────────────────────────────────────────────

public class GetProviderOverview_Query : IRequest<Result<ProviderOverview>> { }

public class GetProviderOverview_Handler : IRequestHandler<GetProviderOverview_Query, Result<ProviderOverview>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IEnumerable<IExtractionProvider> _adapters;
    private readonly IProviderAllowList _allow;
    public GetProviderOverview_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IEnumerable<IExtractionProvider> adapters, IProviderAllowList allow)
    { _db = db; _tenant = tenant; _user = user; _adapters = adapters; _allow = allow; }

    public async Task<Result<ProviderOverview>> Handle(GetProviderOverview_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var setting = await ProviderRules.GetOrCreateAsync(_db, tenantId, _user.UserId, false, ct);
        var (calls, cost) = await ProviderRules.MonthUsageAsync(_db, tenantId, ct);
        var adapters = _adapters.Select(a => new ProviderAdapterInfo
        {
            Code = a.Code, DisplayName = a.DisplayName, Models = a.Models.ToList(), IsTestDouble = a.IsTestDouble, AllowedByServer = _allow.IsAllowed(a.Code),
        }).ToList();
        return Result<ProviderOverview>.Success(new ProviderOverview
        {
            Settings = ProviderRules.Dto(setting), Adapters = adapters, CallsThisMonth = calls, EstimatedCostThisMonth = cost,
            RecentUsage = await _db.ExtractionProviderUsages.AsNoTracking().Where(u => u.TenantId == tenantId)
                .OrderByDescending(u => u.OccurredAt).Take(20)
                .Select(u => new ProviderUsageItem
                {
                    OccurredAt = u.OccurredAt, Kind = u.Kind, Outcome = u.Outcome, AdapterCode = u.AdapterCode, Model = u.Model, DurationMs = u.DurationMs,
                    InputUnits = u.InputUnits, OutputUnits = u.OutputUnits, EstimatedCost = u.EstimatedCost, IsTestDouble = u.IsTestDouble,
                    Error = u.Error, SupplierDocumentId = u.SupplierDocumentId,
                }).ToListAsync(ct),
            Note = adapters.Count == 0
                ? "No outside reading provider is installed on this server. External AI is off. PDF text, OCR and manual entry work without it."
                : "Only adapters installed and allowed on this server are listed. A test double gives simulated results, never a live capability.",
        });
    }
}

// ── Save settings (never enables) ──────────────────────────────────────────────────────────────

public class SaveProviderSettings_Command : IRequest<Result<ProviderSettingsDto>>
{
    public int ExpectedVersion { get; set; }
    public string? AdapterCode { get; set; }
    public string? Model { get; set; }
    public string? CredentialReference { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxFileMb { get; set; } = 5;
    public int MaxPages { get; set; } = 5;
    public int MonthlyCallLimit { get; set; }
    public decimal MonthlyCostLimit { get; set; }
    public decimal EstimatedCostPerCall { get; set; }
    public List<Guid> AllowedSupplierIds { get; set; } = new();
}

public class SaveProviderSettings_Handler : IRequestHandler<SaveProviderSettings_Command, Result<ProviderSettingsDto>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IEnumerable<IExtractionProvider> _adapters;
    private readonly IProviderAllowList _allow;
    public SaveProviderSettings_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IEnumerable<IExtractionProvider> adapters, IProviderAllowList allow)
    { _db = db; _tenant = tenant; _user = user; _adapters = adapters; _allow = allow; }

    public async Task<Result<ProviderSettingsDto>> Handle(SaveProviderSettings_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<ProviderSettingsDto> Fail(string m, string code) => Result<ProviderSettingsDto>.Failure(m, code);
        if (c.AdapterCode is { Length: > 0 })
        {
            var adapter = _adapters.FirstOrDefault(a => a.Code == c.AdapterCode);
            if (adapter is null || !_allow.IsAllowed(adapter.Code))
                return Fail("This adapter is not installed or not allowed on this server.", ProviderErrors.NotAllowed);
            if (c.Model is null || !adapter.Models.Contains(c.Model)) return Fail("Choose one of the adapter's models.", ProviderErrors.Invalid);
        }
        if (c.CredentialReference is { Length: > 0 } && !CredentialReference.IsValid(c.CredentialReference))
            return Fail("Give the NAME of a server secret as env:NAME (capital letters, digits, _). Never paste a key here.", ProviderErrors.Invalid);
        if (c.TimeoutSeconds is < 5 or > 120 || c.MaxFileMb is < 1 or > 20 || c.MaxPages is < 1 or > 50 || c.MonthlyCallLimit is < 0 or > 100_000
            || c.MonthlyCostLimit < 0m || c.MonthlyCostLimit > 10_000_000m || c.EstimatedCostPerCall < 0m || c.EstimatedCostPerCall > 100_000m || c.AllowedSupplierIds.Count > 500)
            return Fail("A limit is out of range (time 5-120 s, size 1-20 MB, pages 1-50, limits zero or more).", ProviderErrors.Invalid);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var s = await ProviderRules.GetOrCreateAsync(_db, tenantId, _user.UserId, true, ct);
        if (s.Version != c.ExpectedVersion)
            return Fail($"The settings were changed meanwhile (now version {s.Version}). Reload first.", ProviderErrors.StaleVersion);
        var before = ProviderRules.Fingerprint(s);
        s.AdapterCode = string.IsNullOrWhiteSpace(c.AdapterCode) ? null : c.AdapterCode;
        s.Model = s.AdapterCode is null ? null : c.Model;
        s.CredentialReference = string.IsNullOrWhiteSpace(c.CredentialReference) ? null : c.CredentialReference;
        s.TimeoutSeconds = c.TimeoutSeconds;
        s.MaxFileMb = c.MaxFileMb;
        s.MaxPages = c.MaxPages;
        s.MonthlyCallLimit = c.MonthlyCallLimit;
        s.MonthlyCostLimit = c.MonthlyCostLimit;
        s.EstimatedCostPerCall = c.EstimatedCostPerCall;
        s.AllowedSupplierIdsJson = JsonSerializer.Serialize(c.AllowedSupplierIds.Distinct().ToList());
        if (ProviderRules.Fingerprint(s) != before)
        {
            // A different adapter, model or credential needs a new connection test: switched off.
            s.IsEnabled = false;
            s.LastProbeOkAt = null;
            s.LastProbeFingerprint = null;
        }
        if (s.IsEnabled && (s.MonthlyCallLimit == 0 || s.MonthlyCostLimit == 0m)) s.IsEnabled = false;
        s.Version += 1;
        s.UpdatedByUserId = _user.UserId;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<ProviderSettingsDto>.Success(ProviderRules.Dto(s));
    }
}

// ── Connection test (sends no business data) ───────────────────────────────────────────────────

public class ProbeProvider_Command : IRequest<Result<ProviderSettingsDto>> { }

public class ProbeProvider_Handler : IRequestHandler<ProbeProvider_Command, Result<ProviderSettingsDto>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IEnumerable<IExtractionProvider> _adapters;
    private readonly IProviderAllowList _allow;
    private readonly ICredentialResolver _credentials;
    public ProbeProvider_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IEnumerable<IExtractionProvider> adapters,
        IProviderAllowList allow, ICredentialResolver credentials)
    { _db = db; _tenant = tenant; _user = user; _adapters = adapters; _allow = allow; _credentials = credentials; }

    public async Task<Result<ProviderSettingsDto>> Handle(ProbeProvider_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var s = await ProviderRules.GetOrCreateAsync(_db, tenantId, _user.UserId, false, ct);
        var adapter = _adapters.FirstOrDefault(a => a.Code == s.AdapterCode);
        string? refusal = null;
        if (adapter is null || !_allow.IsAllowed(adapter.Code)) refusal = "No allowed adapter is saved.";
        var secret = s.CredentialReference is null ? null : _credentials.Resolve(s.CredentialReference);
        if (refusal is null && secret is null) refusal = "The credential reference does not point to a secret on this server.";
        if (refusal is not null)
        {
            ProviderRules.Log(_db, tenantId, _user.UserId, s.AdapterCode ?? "(none)", s.Model, "Probe", "Refused", 0, adapter?.IsTestDouble ?? false, refusal);
            await _db.SaveChangesAsync(ct);
            return Result<ProviderSettingsDto>.Failure(refusal, ProviderErrors.NotAllowed);
        }
        var watch = Stopwatch.StartNew();
        var result = await ProviderRules.CallAsync(t => adapter!.ProbeAsync(new ProviderCall { Model = s.Model!, Credential = secret!, Timeout = TimeSpan.FromSeconds(s.TimeoutSeconds) }, t),
            TimeSpan.FromSeconds(s.TimeoutSeconds), secret, ct);
        ProviderRules.Log(_db, tenantId, _user.UserId, adapter!.Code, s.Model, "Probe", result.Success ? "Succeeded" : "Failed", (int)watch.ElapsedMilliseconds,
            adapter.IsTestDouble, result.Success ? null : result.Error);
        if (result.Success)
        {
            s.LastProbeOkAt = DateTime.UtcNow;
            s.LastProbeFingerprint = ProviderRules.Fingerprint(s);
        }
        await _db.SaveChangesAsync(ct);
        return result.Success
            ? Result<ProviderSettingsDto>.Success(ProviderRules.Dto(s))
            : Result<ProviderSettingsDto>.Failure("The connection test failed: " + result.Error, ProviderErrors.Failed);
    }
}

// ── Switch on / off ────────────────────────────────────────────────────────────────────────────

public class SetProviderEnabled_Command : IRequest<Result<ProviderSettingsDto>>
{
    public bool Enabled { get; set; }
}

public class SetProviderEnabled_Handler : IRequestHandler<SetProviderEnabled_Command, Result<ProviderSettingsDto>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IEnumerable<IExtractionProvider> _adapters;
    private readonly IProviderAllowList _allow;
    private readonly ICredentialResolver _credentials;
    public SetProviderEnabled_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IEnumerable<IExtractionProvider> adapters,
        IProviderAllowList allow, ICredentialResolver credentials)
    { _db = db; _tenant = tenant; _user = user; _adapters = adapters; _allow = allow; _credentials = credentials; }

    public async Task<Result<ProviderSettingsDto>> Handle(SetProviderEnabled_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var s = await ProviderRules.GetOrCreateAsync(_db, tenantId, _user.UserId, true, ct);
        if (c.Enabled)
        {
            var adapter = _adapters.FirstOrDefault(a => a.Code == s.AdapterCode);
            string? refusal =
                adapter is null || !_allow.IsAllowed(adapter.Code) ? "No allowed adapter is saved."
                : s.CredentialReference is null || _credentials.Resolve(s.CredentialReference) is null ? "The credential reference does not point to a secret on this server."
                : s.MonthlyCallLimit == 0 || s.MonthlyCostLimit == 0m ? "Set the monthly call limit and the monthly cost limit first."
                : s.LastProbeOkAt is null || s.LastProbeFingerprint != ProviderRules.Fingerprint(s) ? "Run a successful connection test with the saved adapter, model and credential first."
                : null;
            if (refusal is not null)
            {
                ProviderRules.Log(_db, tenantId, _user.UserId, s.AdapterCode ?? "(none)", s.Model, "Enable", "Refused", 0, adapter?.IsTestDouble ?? false, refusal);
                await _db.SaveChangesAsync(ct);
                if (tx is not null) await tx.CommitAsync(ct);
                return Result<ProviderSettingsDto>.Failure(refusal, ProviderErrors.NotAllowed);
            }
        }
        s.IsEnabled = c.Enabled;
        s.Version += 1;
        s.UpdatedByUserId = _user.UserId;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<ProviderSettingsDto>.Success(ProviderRules.Dto(s));
    }
}

// ── Read a document with the provider (a new draft for review; never posts) ────────────────────

public class ReadWithProvider_Command : IRequest<Result<SupplierDocument_Response>>
{
    public Guid DocumentId { get; set; }
}

public class ReadWithProvider_Handler : IRequestHandler<ReadWithProvider_Command, Result<SupplierDocument_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IEnumerable<IExtractionProvider> _adapters;
    private readonly IProviderAllowList _allow;
    private readonly ICredentialResolver _credentials;
    public ReadWithProvider_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IEnumerable<IExtractionProvider> adapters,
        IProviderAllowList allow, ICredentialResolver credentials)
    { _db = db; _tenant = tenant; _user = user; _adapters = adapters; _allow = allow; _credentials = credentials; }

    public async Task<Result<SupplierDocument_Response>> Handle(ReadWithProvider_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var userId = _user.UserId;
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        // The settings row is locked first, so two reads at once cannot both pass the monthly limit.
        var s = await ProviderRules.GetOrCreateAsync(_db, tenantId, userId, true, ct);
        var doc = await _db.SupplierDocuments
            .FromSqlInterpolated($@"SELECT * FROM supplier_documents WHERE ""TenantId"" = {tenantId} AND ""Id"" = {c.DocumentId} FOR UPDATE")
            .IgnoreQueryFilters().FirstOrDefaultAsync(ct);
        if (doc is null) return Result<SupplierDocument_Response>.Failure("Document not found.", SupplierDocumentErrors.NotFound);
        if (doc.Status == SupplierDocumentStatus.Posted) return Result<SupplierDocument_Response>.Failure("This document is already posted.", SupplierDocumentErrors.AlreadyPosted);
        if (doc.Status == SupplierDocumentStatus.Rejected) return Result<SupplierDocument_Response>.Failure("This document was rejected.", SupplierDocumentErrors.Rejected);

        var adapter = _adapters.FirstOrDefault(a => a.Code == s.AdapterCode);
        var draft = SupplierDocumentRules.ReadDraft(doc.DraftJson);
        var scope = ProviderRules.Suppliers(s);
        var (calls, cost) = await ProviderRules.MonthUsageAsync(_db, tenantId, ct);
        var secret = s.CredentialReference is null ? null : _credentials.Resolve(s.CredentialReference);
        (string? refusal, string? code) =
            !s.IsEnabled ? ("The optional provider is switched off.", ProviderErrors.Off)
            : adapter is null || !_allow.IsAllowed(adapter.Code) ? ("The saved adapter is not installed or not allowed on this server.", ProviderErrors.NotAllowed)
            : s.LastProbeFingerprint != ProviderRules.Fingerprint(s) ? ("The connection test does not match the saved settings.", ProviderErrors.NotAllowed)
            : secret is null ? ("The credential reference does not point to a secret on this server.", ProviderErrors.NotAllowed)
            : scope.Count > 0 && (draft.SupplierId is not Guid sid || !scope.Contains(sid)) ? ("The provider is not switched on for this supplier. Choose the supplier and save the draft first.", ProviderErrors.NotAllowed)
            : doc.SizeBytes > s.MaxFileMb * 1024L * 1024L || (doc.PageCount ?? 1) > s.MaxPages ? ("The file is larger than the provider limits.", ProviderErrors.Limit)
            : calls >= s.MonthlyCallLimit ? ($"The monthly call limit ({s.MonthlyCallLimit}) is reached.", ProviderErrors.Limit)
            : cost + s.EstimatedCostPerCall > s.MonthlyCostLimit ? ($"The monthly cost limit (₹{s.MonthlyCostLimit:0.00}) would be passed.", ProviderErrors.Limit)
            : ((string?)null, (string?)null);
        if (refusal is not null)
        {
            ProviderRules.Log(_db, tenantId, userId, s.AdapterCode ?? "(none)", s.Model, "Extract", "Refused", 0, adapter?.IsTestDouble ?? false, refusal, doc.Id);
            SupplierDocumentRules.Log(_db, doc, "ProviderRefused", userId, refusal);
            await _db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return Result<SupplierDocument_Response>.Failure(refusal, code!);
        }

        var bytes = await _db.SupplierDocumentFiles.AsNoTracking().Where(f => f.TenantId == tenantId && f.SupplierDocumentId == doc.Id)
            .Select(f => f.Content).FirstAsync(ct);
        var watch = Stopwatch.StartNew();
        var result = await ProviderRules.CallAsync(t => adapter!.ExtractAsync(new ProviderCall { Model = s.Model!, Credential = secret!, Timeout = TimeSpan.FromSeconds(s.TimeoutSeconds) }, bytes, doc.ContentType, t),
            TimeSpan.FromSeconds(s.TimeoutSeconds), secret, ct);
        var ms = (int)watch.ElapsedMilliseconds;
        var label = adapter!.IsTestDouble ? " (test double: simulated, not a live provider)" : string.Empty;
        ProviderRules.Log(_db, tenantId, userId, adapter.Code, s.Model, "Extract", result.Success ? "Succeeded" : "Failed", ms, adapter.IsTestDouble,
            result.Success ? null : result.Error, doc.Id, result.InputUnits, result.OutputUnits, s.EstimatedCostPerCall);
        if (!result.Success || result.Draft is null)
        {
            SupplierDocumentRules.Log(_db, doc, "ProviderFailed", userId, (result.Error ?? "No draft returned.") + label, ms);
            await _db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return Result<SupplierDocument_Response>.Failure("The provider could not read the file: " + (result.Error ?? "no draft returned") + ". Type the draft by hand.", ProviderErrors.Failed);
        }

        // The provider's values become a NEW draft version for review. Our item matches come only from the
        // supplier's saved aliases; the receiving place and remarks stay as a person chose them.
        var read = result.Draft;
        read.SupplierId ??= draft.SupplierId;
        read.ReceivingKind = draft.ReceivingKind;
        read.ReceivingLocationId = draft.ReceivingLocationId;
        read.Remarks = draft.Remarks;
        foreach (var line in read.Lines) { line.ProductVariantId = null; line.ProductLabel = null; }
        if (read.Lines.Count > 100) read.Lines = read.Lines.Take(100).ToList();
        if (read.SupplierId is Guid supplierId) await TemplateRules.MapItemsAsync(_db, tenantId, supplierId, read, ct);
        var wasApproved = doc.Status == SupplierDocumentStatus.Approved;
        doc.DraftJson = SupplierDocumentRules.WriteDraft(read);
        doc.DraftVersion += 1;
        doc.Status = SupplierDocumentStatus.ReviewRequired;
        doc.ApprovedVersion = null;
        doc.ApprovedByUserId = null;
        doc.ApprovedAt = null;
        doc.ExtractionMethod = "Provider";
        doc.UpdatedAt = DateTime.UtcNow;
        SupplierDocumentRules.Log(_db, doc, "ProviderRead", userId,
            $"{adapter.DisplayName} / {s.Model}: {read.Lines.Count} line(s), {read.UncertainFields.Count} value(s) to check{label}", ms);
        if (wasApproved) SupplierDocumentRules.Log(_db, doc, "ApprovalCleared", userId, "The draft was read again; it must be approved again.");
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));
    }
}
