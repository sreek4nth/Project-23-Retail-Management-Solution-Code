using System.Text.RegularExpressions;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Admin;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Admin;

// ---------------------------------------------------------------------------------------------------------------
// W5.1-2a (W5.1-02; HW-02, HW-03, HW-07, HW-08; NR-21, NR-22): scanner and printer profiles.
//   - Owner: any profile, including whole-business ones. Manager: profiles of shops where they may manage the shop.
//     Others may only read the profiles that apply to their own open shift (the counter needs its scanner setting).
//   - Every change is a new version (Version + 1); a change made on an older version is refused (two people editing).
//   - A test result is the tester's report of a test on the device (Passed / Failed with a note). It is not a
//     qualification: physical qualification needs the actual device and is recorded in the W5.1 check run.
//   - Scanner input checks: prefix / suffix up to 10 printable characters, end key Enter or Tab, repeat-read window
//     0-1000 ms (0 = nothing dropped, the default, which keeps today's behaviour).
// ---------------------------------------------------------------------------------------------------------------
public static class DeviceErrors
{
    public const string Forbidden = "device_forbidden";
    public const string Invalid = "device_invalid";
    public const string NotFound = "device_not_found";
    public const string Changed = "device_profile_changed";
}

public class DeviceProfileItem
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Connection { get; set; } = string.Empty;
    public string? DriverNotes { get; set; }
    public string? BrowserOs { get; set; }
    public Guid? ShopId { get; set; }
    public string? ShopName { get; set; }
    public Guid? CounterId { get; set; }
    public string? CounterName { get; set; }
    public string? ScannerPrefix { get; set; }
    public string? ScannerSuffix { get; set; }
    public string ScannerTerminator { get; set; } = "Enter";
    public int DuplicateWindowMs { get; set; }
    public string? PaperLayout { get; set; }
    public int Version { get; set; }
    public bool IsActive { get; set; }
    public DateTime? LastTestAt { get; set; }
    public string? LastTestOutcome { get; set; }
    public string? LastTestNote { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

internal static class DeviceAccess
{
    public static bool IsOwner(string? role) => role is nameof(UserRole.BoutiqueOwner) or nameof(UserRole.SuperAdmin);

    /// <summary>May this user change a profile for this place? Whole business: owner only.</summary>
    public static async Task<bool> MayManageAsync(IAppDbContext db, Guid tenantId, ICurrentUserContext user, Guid? shopId, CancellationToken ct)
    {
        if (IsOwner(user.Role)) return true;
        if (!RoleNames.IsManagerOrAbove(user.Role) || shopId is null) return false;
        return await ShopScopeService.UserHasAsync(db, tenantId, user.UserId, user.Role, shopId.Value, ShopCapability.ManageShop, ct);
    }

    public static async Task<List<DeviceProfileItem>> ItemsAsync(IAppDbContext db, IQueryable<DeviceProfile> q, CancellationToken ct)
    {
        var rows = await q.OrderBy(d => d.Kind).ThenBy(d => d.Alias).Take(500).ToListAsync(ct);
        var shopIds = rows.Where(r => r.ShopId != null).Select(r => r.ShopId!.Value).Distinct().ToList();
        var counterIds = rows.Where(r => r.CounterId != null).Select(r => r.CounterId!.Value).Distinct().ToList();
        var shops = await db.Shops.AsNoTracking().Where(s => shopIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var counters = await db.Counters.AsNoTracking().Where(c => counterIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return rows.Select(r => new DeviceProfileItem
        {
            Id = r.Id, Kind = r.Kind, Alias = r.Alias, Model = r.Model, Connection = r.Connection, DriverNotes = r.DriverNotes,
            BrowserOs = r.BrowserOs, ShopId = r.ShopId, ShopName = r.ShopId is Guid s && shops.TryGetValue(s, out var sn) ? sn : null,
            CounterId = r.CounterId, CounterName = r.CounterId is Guid c && counters.TryGetValue(c, out var cn) ? cn : null,
            ScannerPrefix = r.ScannerPrefix, ScannerSuffix = r.ScannerSuffix, ScannerTerminator = r.ScannerTerminator ?? "Enter",
            DuplicateWindowMs = r.DuplicateWindowMs, PaperLayout = r.PaperLayout, Version = r.Version, IsActive = r.IsActive,
            LastTestAt = r.LastTestAt, LastTestOutcome = r.LastTestOutcome, LastTestNote = r.LastTestNote, UpdatedAt = r.UpdatedAt ?? r.CreatedAt,
        }).ToList();
    }
}

// ---- list (owner / manager) -----------------------------------------------------------------------------------
public class ListDeviceProfiles_Query : IRequest<Result<List<DeviceProfileItem>>> { }

public class ListDeviceProfiles_Handler : IRequestHandler<ListDeviceProfiles_Query, Result<List<DeviceProfileItem>>>
{
    private readonly IAppDbContext _db; private readonly ITenantContext _tenant; private readonly ICurrentUserContext _user;
    public ListDeviceProfiles_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<List<DeviceProfileItem>>> Handle(ListDeviceProfiles_Query request, CancellationToken ct)
    {
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<List<DeviceProfileItem>>.Failure("Only an owner or manager can see the device profiles.", DeviceErrors.Forbidden);
        var tenantId = _tenant.TenantId;
        var q = _db.DeviceProfiles.AsNoTracking().Where(d => d.TenantId == tenantId);
        var visible = await ShopScopeService.VisibleShopIdsAsync(_db, tenantId, _user.UserId, _user.Role, ct);
        if (visible is not null)
        {
            var ids = visible.ToList();
            q = q.Where(d => d.ShopId == null || ids.Contains(d.ShopId.Value));
        }
        return Result<List<DeviceProfileItem>>.Success(await DeviceAccess.ItemsAsync(_db, q, ct));
    }
}

// ---- the profiles for my counter (any signed-in user) ---------------------------------------------------------
public class DevicesForMyCounter_Response
{
    public DeviceProfileItem? Scanner { get; set; }
    public DeviceProfileItem? Printer { get; set; }
}

public class GetDevicesForMyCounter_Query : IRequest<Result<DevicesForMyCounter_Response>> { }

public class GetDevicesForMyCounter_Handler : IRequestHandler<GetDevicesForMyCounter_Query, Result<DevicesForMyCounter_Response>>
{
    private readonly IAppDbContext _db; private readonly ITenantContext _tenant; private readonly ICurrentUserContext _user;
    public GetDevicesForMyCounter_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    /// <summary>The active profile of each kind for the user's open shift: its counter first, then its shop, then
    /// the whole business. With no open shift only whole-business profiles apply.</summary>
    public async Task<Result<DevicesForMyCounter_Response>> Handle(GetDevicesForMyCounter_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var shift = await _db.Shifts.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.CashierUserId == _user.UserId && s.Status == ShiftStatus.Open)
            .OrderByDescending(s => s.OpenedAt)
            .Select(s => new { s.ShopId, s.CounterId })
            .FirstOrDefaultAsync(ct);
        var shopId = shift?.ShopId;
        var counterId = shift?.CounterId;
        var q = _db.DeviceProfiles.AsNoTracking().Where(d => d.TenantId == tenantId && d.IsActive
            && (d.ShopId == null || (shopId != null && d.ShopId == shopId && (d.CounterId == null || d.CounterId == counterId))));
        var items = await DeviceAccess.ItemsAsync(_db, q, ct);
        DeviceProfileItem? Pick(string kind) => items.Where(i => i.Kind == kind)
            .OrderByDescending(i => i.CounterId != null ? 2 : i.ShopId != null ? 1 : 0)
            .ThenByDescending(i => i.UpdatedAt)
            .FirstOrDefault();
        return Result<DevicesForMyCounter_Response>.Success(new DevicesForMyCounter_Response { Scanner = Pick("Scanner"), Printer = Pick("Printer") });
    }
}

// ---- save (new or new version) ---------------------------------------------------------------------------------
public class SaveDeviceProfile_Command : IRequest<Result<DeviceProfileItem>>
{
    public Guid? Id { get; set; }
    public int? ExpectedVersion { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Connection { get; set; } = string.Empty;
    public string? DriverNotes { get; set; }
    public string? BrowserOs { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }
    public string? ScannerPrefix { get; set; }
    public string? ScannerSuffix { get; set; }
    public string? ScannerTerminator { get; set; }
    public int DuplicateWindowMs { get; set; }
    public string? PaperLayout { get; set; }
    public bool IsActive { get; set; } = true;
}

public class SaveDeviceProfile_Handler : IRequestHandler<SaveDeviceProfile_Command, Result<DeviceProfileItem>>
{
    private static readonly Regex Printable = new("^[\\x21-\\x7E]{1,10}$");
    private readonly IAppDbContext _db; private readonly ITenantContext _tenant; private readonly ICurrentUserContext _user; private readonly IAuditLogService _audit;
    public SaveDeviceProfile_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit) { _db = db; _tenant = tenant; _user = user; _audit = audit; }

    private static Result<DeviceProfileItem> Bad(string message) => Result<DeviceProfileItem>.Failure(message, DeviceErrors.Invalid);
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public async Task<Result<DeviceProfileItem>> Handle(SaveDeviceProfile_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var kind = c.Kind?.Trim();
        if (kind is not ("Scanner" or "Printer")) return Bad("Choose Scanner or Printer.");
        var alias = Clean(c.Alias); var model = Clean(c.Model); var connection = Clean(c.Connection);
        if (alias is null || alias.Length > 80) return Bad("Give a name of up to 80 characters.");
        if (model is null || model.Length > 120) return Bad("Give the model as written on the device (up to 120 characters).");
        if (connection is null || connection.Length > 60) return Bad("Give the connection (up to 60 characters), e.g. USB keyboard mode.");
        if (Clean(c.DriverNotes)?.Length > 500) return Bad("Driver notes: up to 500 characters.");
        if (Clean(c.BrowserOs)?.Length > 120) return Bad("Browser / OS: up to 120 characters.");
        if (c.CounterId is not null && c.ShopId is null) return Bad("Choose the shop of the counter.");

        string? prefix = null, suffix = null, terminator = null; var window = 0; string? paper = null;
        if (kind == "Scanner")
        {
            prefix = Clean(c.ScannerPrefix); suffix = Clean(c.ScannerSuffix);
            if (prefix is not null && !Printable.IsMatch(prefix)) return Bad("Prefix: up to 10 visible characters, no spaces.");
            if (suffix is not null && !Printable.IsMatch(suffix)) return Bad("Suffix: up to 10 visible characters, no spaces.");
            terminator = Clean(c.ScannerTerminator) ?? "Enter";
            if (terminator is not ("Enter" or "Tab")) return Bad("End key: Enter or Tab.");
            if (c.DuplicateWindowMs is < 0 or > 1000) return Bad("Repeat-read window: 0 to 1000 ms.");
            window = c.DuplicateWindowMs;
        }
        else
        {
            paper = Clean(c.PaperLayout);
            if (paper?.Length > 60) return Bad("Paper layout: up to 60 characters.");
        }

        if (c.ShopId is Guid shop && !await _db.Shops.AsNoTracking().AnyAsync(s => s.Id == shop && s.TenantId == tenantId, ct))
            return Bad("Shop not found.");
        if (c.CounterId is Guid counter && !await _db.Counters.AsNoTracking().AnyAsync(k => k.Id == counter && k.TenantId == tenantId && k.ShopId == c.ShopId, ct))
            return Bad("That counter is not in the chosen shop.");
        if (!await DeviceAccess.MayManageAsync(_db, tenantId, _user, c.ShopId, ct))
            return Result<DeviceProfileItem>.Failure(c.ShopId is null
                ? "Only the owner can set a device for the whole business."
                : "You may not set devices for this shop.", DeviceErrors.Forbidden);

        DeviceProfile row;
        string what;
        if (c.Id is Guid id)
        {
            var existing = await _db.DeviceProfiles.FirstOrDefaultAsync(d => d.Id == id && d.TenantId == tenantId, ct);
            if (existing is null) return Result<DeviceProfileItem>.Failure("Device profile not found.", DeviceErrors.NotFound);
            row = existing;
            if (!await DeviceAccess.MayManageAsync(_db, tenantId, _user, row.ShopId, ct))
                return Result<DeviceProfileItem>.Failure("You may not change this device profile.", DeviceErrors.Forbidden);
            if (row.Kind != kind) return Bad("The kind of a device cannot be changed; add a new profile.");
            if (c.ExpectedVersion != row.Version)
                return Result<DeviceProfileItem>.Failure($"This profile was changed meanwhile (now version {row.Version}). Reload it and make your change again.", DeviceErrors.Changed);
            row.Version += 1;
            row.UpdatedAt = DateTime.UtcNow;
            what = "changed";
            // W5.1-5 (found in the manual check): a recorded test was made with the earlier settings, so it does not
            // apply to the new version. It is cleared here; the audit log keeps the earlier test and its version.
            if (row.LastTestAt is not null)
            {
                what += $"; the earlier test ({row.LastTestOutcome}, version {row.Version - 1}) no longer applies";
                row.LastTestAt = null; row.LastTestOutcome = null; row.LastTestNote = null; row.LastTestByUserId = null;
            }
        }
        else
        {
            row = new DeviceProfile { TenantId = tenantId, Kind = kind, Version = 1 };
            _db.DeviceProfiles.Add(row);
            what = "added";
        }

        row.Alias = alias; row.Model = model; row.Connection = connection;
        row.DriverNotes = Clean(c.DriverNotes); row.BrowserOs = Clean(c.BrowserOs);
        row.ShopId = c.ShopId; row.CounterId = c.CounterId;
        row.ScannerPrefix = prefix; row.ScannerSuffix = suffix; row.ScannerTerminator = terminator; row.DuplicateWindowMs = window;
        row.PaperLayout = paper; row.IsActive = c.IsActive; row.UpdatedByUserId = _user.UserId;

        _audit.LogInTransaction(AuditAction.ConfigurationChanged, "DeviceProfile",
            $"{kind} profile '{alias}' {what} (version {row.Version}, {(row.IsActive ? "active" : "not active")}).", row.Id);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<DeviceProfileItem>.Failure("This profile was changed meanwhile. Reload it and make your change again.", DeviceErrors.Changed);
        }
        var saved = await DeviceAccess.ItemsAsync(_db, _db.DeviceProfiles.AsNoTracking().Where(d => d.Id == row.Id), ct);
        return Result<DeviceProfileItem>.Success(saved[0]);
    }
}

// ---- record a test result --------------------------------------------------------------------------------------
public class RecordDeviceTest_Command : IRequest<Result<DeviceProfileItem>>
{
    public Guid Id { get; set; }
    public string Outcome { get; set; } = string.Empty;   // Passed | Failed
    public string? Note { get; set; }
}

public class RecordDeviceTest_Handler : IRequestHandler<RecordDeviceTest_Command, Result<DeviceProfileItem>>
{
    private readonly IAppDbContext _db; private readonly ITenantContext _tenant; private readonly ICurrentUserContext _user; private readonly IAuditLogService _audit;
    public RecordDeviceTest_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit) { _db = db; _tenant = tenant; _user = user; _audit = audit; }

    public async Task<Result<DeviceProfileItem>> Handle(RecordDeviceTest_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var outcome = c.Outcome?.Trim();
        if (outcome is not ("Passed" or "Failed")) return Result<DeviceProfileItem>.Failure("Choose Passed or Failed.", DeviceErrors.Invalid);
        var note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim();
        if (outcome == "Failed" && note is null) return Result<DeviceProfileItem>.Failure("Say what failed.", DeviceErrors.Invalid);
        if (note?.Length > 300) return Result<DeviceProfileItem>.Failure("Note: up to 300 characters.", DeviceErrors.Invalid);
        var row = await _db.DeviceProfiles.FirstOrDefaultAsync(d => d.Id == c.Id && d.TenantId == tenantId, ct);
        if (row is null) return Result<DeviceProfileItem>.Failure("Device profile not found.", DeviceErrors.NotFound);
        if (!await DeviceAccess.MayManageAsync(_db, tenantId, _user, row.ShopId, ct))
            return Result<DeviceProfileItem>.Failure("You may not record tests for this device.", DeviceErrors.Forbidden);
        row.LastTestAt = DateTime.UtcNow; row.LastTestOutcome = outcome; row.LastTestNote = note; row.LastTestByUserId = _user.UserId;
        _audit.LogInTransaction(AuditAction.ConfigurationChanged, "DeviceProfile",
            $"{row.Kind} profile '{row.Alias}' version {row.Version} test recorded: {outcome}.", row.Id);
        await _db.SaveChangesAsync(ct);
        var saved = await DeviceAccess.ItemsAsync(_db, _db.DeviceProfiles.AsNoTracking().Where(d => d.Id == row.Id), ct);
        return Result<DeviceProfileItem>.Success(saved[0]);
    }
}
