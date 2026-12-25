using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Bulk;
using BoutiquePOS.Application.Features.CustomerOpeningBalance;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Bulk;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.OpeningData;

// ---------------------------------------------------------------------------------------------------------------
// W6-1a (W6-01; NR-23, NR-24): opening data import for customers, suppliers and their opening dues.
//   - Owner only, enforced here and at the API. Opening money is approved by the owner / accountant (DEC-10).
//   - Preview is a dry run: every row is checked against the file and the saved data and gets a status
//     (New, AlreadyImported, Conflict, Invalid, DuplicateInFile) and the dues are totalled per legal entity.
//     Nothing is saved by a preview.
//   - Import takes the exact rows of the preview (the batch hash must match) and saves only the New rows, in one
//     transaction under the business's bulk-job lock. Rows that are not imported go to the job's rejection log.
//   - Replay: the same request with the same Idempotency-Key returns the first receipt; the same file sent again
//     with a new key finds every row "already imported", so nothing is added twice.
//   - Matching (nothing is changed on a saved record): customer by mobile number; supplier by GSTIN, else by name;
//     a customer due by the customer's mobile; a supplier due by supplier code, else GSTIN, else name.
//   - Dues go to the books of the legal entity of the given shop (main shop when empty), one active opening due per
//     party per entity. A customer due is an "OpeningBalance" ledger row (C4 G-01); a supplier due is a posted
//     opening bill without lines ("OPENING-<shop code>"), so the normal supplier payment screen can pay it.
//   - Only amounts owed TO the business by customers and BY the business to suppliers. Advances / credit balances
//     are not imported here (refused with a reason). The old system's bill history is not converted (W6 excluded).
// ---------------------------------------------------------------------------------------------------------------

public static class OpeningImportKinds
{
    public const string Customers = "Customers";
    public const string Suppliers = "Suppliers";
    public const string CustomerDues = "CustomerDues";
    public const string SupplierDues = "SupplierDues";
    public const string OpeningStock = "OpeningStock";   // W6-1b
    public static readonly string[] All = { Customers, Suppliers, CustomerDues, SupplierDues, OpeningStock };
    public static string JobKind(string kind) => kind == OpeningStock ? OpeningStock : "Opening" + kind;   // BulkJob.Kind (max 30)
    public static bool IsOpeningJob(string jobKind) => jobKind.StartsWith("Opening", StringComparison.Ordinal);
}

public static class OpeningImportErrors
{
    public const string Forbidden = "opening_forbidden";
    public const string Invalid = "opening_invalid";
    public const string StalePreview = "opening_preview_changed";
}

public static class OpeningRowStatus
{
    public const string New = "New";
    public const string AlreadyImported = "AlreadyImported";
    public const string Conflict = "Conflict";
    public const string Invalid = "Invalid";
    public const string DuplicateInFile = "DuplicateInFile";
}

public class OpeningRowInput
{
    public int RowNumber { get; set; }
    public string? Name { get; set; }
    public string? Mobile { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? ContactPerson { get; set; }
    public string? Gstin { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Pincode { get; set; }
    public string? SupplierCode { get; set; }
    public string? ShopCode { get; set; }
    public decimal? Amount { get; set; }
    public DateOnly? AsOfDate { get; set; }
    public string? Reference { get; set; }
    // W6-1b opening stock
    public string? Sku { get; set; }
    public string? GodownCode { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? UnitCost { get; set; }
}

public class OpeningRowResult
{
    public int RowNumber { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;        // mobile, GSTIN, supplier code or name
    public string? Name { get; set; }
    public string? EntityName { get; set; }
    public decimal? Amount { get; set; }
    public List<string> Messages { get; set; } = new();
}

public class OpeningEntityTotal
{
    public Guid? LegalEntityId { get; set; }
    public string EntityName { get; set; } = string.Empty;
    public int NewRows { get; set; }
    public decimal NewAmount { get; set; }
    public int AlreadyImportedRows { get; set; }
    public decimal AlreadyImportedAmount { get; set; }
}

public class OpeningPreview_Response
{
    public string Kind { get; set; } = string.Empty;
    public string BatchHash { get; set; } = string.Empty;
    public int TotalRows { get; set; }
    public int NewRows { get; set; }
    public int AlreadyImportedRows { get; set; }
    public int ConflictRows { get; set; }
    public int InvalidRows { get; set; }
    public int DuplicateRows { get; set; }
    public List<OpeningEntityTotal> EntityTotals { get; set; } = new();
    public List<OpeningRowResult> Rows { get; set; } = new();
}

public class OpeningImport_Response : OpeningPreview_Response
{
    public Guid JobId { get; set; }
    public int ImportedRows { get; set; }
    public int RejectedRows { get; set; }
    public int DurationMs { get; set; }
}

// ── Preview (dry run) ───────────────────────────────────────────────────────────────────────────────────────

public class OpeningPreview_Query : IRequest<Result<OpeningPreview_Response>>
{
    public string Kind { get; set; } = string.Empty;
    public List<OpeningRowInput> Rows { get; set; } = new();
}

public class OpeningPreview_Handler : IRequestHandler<OpeningPreview_Query, Result<OpeningPreview_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public OpeningPreview_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<OpeningPreview_Response>> Handle(OpeningPreview_Query q, CancellationToken ct)
    {
        var check = await OpeningRules.CheckRequestAsync(_db, _tenant.TenantId, _user, q.Kind, q.Rows, ct);
        if (check is not null) return Result<OpeningPreview_Response>.Failure(check.Value.Message, check.Value.Code);
        var plan = await OpeningRules.PlanAsync(_db, _tenant.TenantId, q.Kind, q.Rows, ct);
        return Result<OpeningPreview_Response>.Success(plan.Response);
    }
}

// ── Import ──────────────────────────────────────────────────────────────────────────────────────────────────

public class OpeningImport_Command : IRequest<Result<OpeningImport_Response>>
{
    public string Kind { get; set; } = string.Empty;
    public string BatchHash { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public List<OpeningRowInput> Rows { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

public class OpeningImport_Handler : IRequestHandler<OpeningImport_Command, Result<OpeningImport_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public OpeningImport_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<OpeningImport_Response>> Handle(OpeningImport_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<OpeningImport_Response> Fail(string m, string code) => Result<OpeningImport_Response>.Failure(m, code);
        var check = await OpeningRules.CheckRequestAsync(_db, tenantId, _user, c.Kind, c.Rows, ct);
        if (check is not null) return Fail(check.Value.Message, check.Value.Code);
        if (string.IsNullOrWhiteSpace(c.BatchHash)) return Fail("Preview the file before importing it.", OpeningImportErrors.Invalid);
        if (!string.Equals(c.BatchHash, OpeningRules.BatchHash(c.Kind, c.Rows), StringComparison.OrdinalIgnoreCase))
            return Fail("The rows are not the ones that were previewed. Preview the file again.", OpeningImportErrors.StalePreview);

        var started = DateTime.UtcNow;
        var clock = Stopwatch.StartNew();
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<OpeningImport_Response>(
            _db, tenantId, c.OperationKey, OperationJournal.OpeningImport, OperationClaim.Fingerprint(c), ct);
        if (claimError is not null) return Fail(claimError, OperationClaim.KeyConflict);
        if (replay) return Result<OpeningImport_Response>.Success(stored!);
        if (!await BulkGateAccess.TryEnterAsync(_db, tenantId, ct)) return Fail(BulkGateAccess.BusyMessage, BulkErrors.Busy);

        // Checked again inside the lock: rows saved since the preview are now "already imported" or a conflict.
        var plan = await OpeningRules.PlanAsync(_db, tenantId, c.Kind, c.Rows, ct);
        var reason = "Opening data import" + (string.IsNullOrWhiteSpace(c.FileName) ? "" : $" {OpeningRules.Trim(c.FileName.Trim(), 80)}");
        var imported = 0;
        foreach (var row in plan.Response.Rows.Where(r => r.Status == OpeningRowStatus.New))
        {
            var input = plan.Inputs[row.RowNumber];
            var error = c.Kind switch
            {
                OpeningImportKinds.Customers => await AddCustomerAsync(tenantId, input, ct),
                OpeningImportKinds.Suppliers => await AddSupplierAsync(tenantId, input, ct),
                OpeningImportKinds.CustomerDues => await AddCustomerDueAsync(input, plan.Targets[row.RowNumber], reason, ct),
                OpeningImportKinds.OpeningStock => await OpeningStockRules.PostAsync(_db, tenantId, _user.UserId, input, plan.StockTargets[row.RowNumber], reason, ct),
                _ => await AddSupplierDueAsync(tenantId, input, plan.Targets[row.RowNumber], reason, ct),
            };
            if (error is not null)
            {
                // Nothing of this import is kept; the batch is all-or-nothing for its New rows.
                if (tx is not null) await tx.RollbackAsync(ct);
                if (_db is DbContext context) context.ChangeTracker.Clear();
                var failed = NewJob(c, started, clock, "Failed");
                failed.TotalRows = c.Rows.Count;
                failed.Error = OpeningRules.Trim($"Row {row.RowNumber}: {error}", 500);
                _db.BulkJobs.Add(failed);
                await _db.SaveChangesAsync(ct);
                return Fail($"Row {row.RowNumber}: {error} Nothing was imported.", OpeningImportErrors.Invalid);
            }
            imported++;
        }

        var rejections = plan.Response.Rows
            .Where(r => r.Status is not (OpeningRowStatus.New or OpeningRowStatus.AlreadyImported))
            .Select(r => new BulkRejection
            {
                RowNumber = r.RowNumber, Sku = OpeningRules.Trim(r.Key, 100), ProductCode = r.Name is null ? null : OpeningRules.Trim(r.Name, 100),
                Reason = OpeningRules.Trim($"{r.Status}: {string.Join(" ", r.Messages)}", 500),
            }).ToList();
        var job = NewJob(c, started, clock, "Completed");
        job.TotalRows = plan.Response.TotalRows;
        job.ImportedRows = imported;
        job.AlreadyImportedRows = plan.Response.AlreadyImportedRows;
        job.ConflictRows = plan.Response.ConflictRows;
        job.RejectedRows = rejections.Count;
        job.RejectionsJson = JsonSerializer.Serialize(rejections);
        _db.BulkJobs.Add(job);
        var money = plan.Response.EntityTotals.Count == 0 ? "" :
            " New amounts: " + string.Join("; ", plan.Response.EntityTotals.Select(t => $"{t.EntityName} {t.NewAmount.ToString("0.00", CultureInfo.InvariantCulture)}")) + ".";
        _audit.LogInTransaction(AuditAction.BulkJobRun, "BulkJob",
            OpeningRules.Trim($"Opening import {c.Kind}{(c.FileName is null ? "" : $" {OpeningRules.Trim(c.FileName, 80)}")}: {imported} imported, {job.AlreadyImportedRows} already there, {job.RejectedRows} not imported.{money}", 1000), job.Id);
        await _db.SaveChangesAsync(ct);

        var response = new OpeningImport_Response
        {
            Kind = plan.Response.Kind, BatchHash = plan.Response.BatchHash, TotalRows = plan.Response.TotalRows,
            NewRows = plan.Response.NewRows, AlreadyImportedRows = plan.Response.AlreadyImportedRows, ConflictRows = plan.Response.ConflictRows,
            InvalidRows = plan.Response.InvalidRows, DuplicateRows = plan.Response.DuplicateRows,
            EntityTotals = plan.Response.EntityTotals, Rows = plan.Response.Rows,
            JobId = job.Id, ImportedRows = imported, RejectedRows = rejections.Count, DurationMs = job.DurationMs,
        };
        await OperationClaim.StoreAsync(_db, tenantId, c.OperationKey, response, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<OpeningImport_Response>.Success(response);
    }

    private async Task<string?> AddCustomerAsync(Guid tenantId, OpeningRowInput r, CancellationToken ct)
    {
        _db.Customers.Add(new Domain.Entities.Customer.Customer
        {
            TenantId = tenantId, Name = r.Name!.Trim(), MobileNumber = OpeningRules.Mobile(r.Mobile)!,
            Email = OpeningRules.Clean(r.Email), Address = OpeningRules.Clean(r.Address), IsActive = true, CreatedAt = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync(ct);
        return null;
    }

    private async Task<string?> AddSupplierAsync(Guid tenantId, OpeningRowInput r, CancellationToken ct)
    {
        var count = await _db.Suppliers.CountAsync(s => s.TenantId == tenantId, ct);
        var code = $"SUP-{count + 1:D3}";
        while (await _db.Suppliers.AnyAsync(s => s.TenantId == tenantId && s.SupplierCode == code, ct)) code = $"SUP-{++count + 1:D3}";
        var supplier = new Supplier
        {
            TenantId = tenantId, SupplierCode = code, Name = r.Name!.Trim(), IsActive = true,
            Remarks = "Opening data import", CreatedByUserId = _user.UserId, CreatedAt = DateTime.UtcNow,
        };
        var contact = new SupplierContact
        {
            SupplierId = supplier.Id, ContactPersonName = OpeningRules.Clean(r.ContactPerson), Phone = OpeningRules.Clean(r.Mobile),
            Email = OpeningRules.Clean(r.Email), Gstin = OpeningRules.Gstin(r.Gstin), AddressLine1 = OpeningRules.Clean(r.Address),
            City = OpeningRules.Clean(r.City), State = OpeningRules.Clean(r.State), Pincode = OpeningRules.Clean(r.Pincode), CreatedAt = DateTime.UtcNow,
        };
        supplier.Contact = contact;
        _db.Suppliers.Add(supplier);
        _db.SupplierContacts.Add(contact);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    private async Task<string?> AddCustomerDueAsync(OpeningRowInput r, OpeningRules.Target target, string reason, CancellationToken ct)
    {
        // The C4 opening-due posting (customer row lock, one active due per customer per entity, audit).
        var result = await new PostCustomerOpeningBalance_Handler(_db, _tenant, _user, _audit).Handle(new PostCustomerOpeningBalance_Command
        {
            CustomerId = target.PartyId, Amount = r.Amount!.Value, AsOfDate = r.AsOfDate!.Value,
            Reference = OpeningRules.Clean(r.Reference) is { } reference ? OpeningRules.Trim(reference, 100) : null,
            Reason = OpeningRules.Trim(reason, 200), ShopId = target.ShopId,
        }, ct);
        return result.IsSuccess ? null : result.Error;
    }

    private async Task<string?> AddSupplierDueAsync(Guid tenantId, OpeningRowInput r, OpeningRules.Target target, string reason, CancellationToken ct)
    {
        var asOf = r.AsOfDate!.Value;
        var at = DateTime.SpecifyKind(asOf.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
        var now = DateTime.UtcNow;
        var bill = new SupplierBill
        {
            TenantId = tenantId, SupplierId = target.PartyId, BillNumber = target.OpeningBillNumber!, BillDate = asOf, ReceivedDate = at,
            State = SupplierBillState.Posted, SubTotal = r.Amount!.Value, TaxTotal = 0m, GrandTotal = r.Amount.Value,
            Remarks = OpeningRules.Trim($"Opening due as of {asOf:yyyy-MM-dd} (not a purchase; no goods){(OpeningRules.Clean(r.Reference) is { } reference ? $" | Ref: {reference}" : "")} | {reason}", 1000),
            PostedAt = now, PostedByUserId = _user.UserId, CreatedAt = now,
        };
        _db.SupplierBills.Add(bill);
        _db.SupplierLedgers.Add(new SupplierLedger
        {
            TenantId = tenantId, SupplierId = target.PartyId, ShopId = target.ShopId, LegalEntityId = target.LegalEntityId,
            MovementType = SupplierLedgerMovementType.BillPosted, ReferenceId = bill.Id, AmountDelta = r.Amount.Value, BalanceAfter = 0m,
            Reason = OpeningRules.Trim($"Opening due {bill.BillNumber} as of {asOf:yyyy-MM-dd}", 500), CreatedByUserId = _user.UserId,
            OccurredAt = at, CreatedAt = now,
        });
        await _db.SaveChangesAsync(ct);
        return null;
    }

    private BulkJob NewJob(OpeningImport_Command c, DateTime started, Stopwatch clock, string status)
    {
        var now = DateTime.UtcNow;
        return new BulkJob
        {
            TenantId = _tenant.TenantId, Kind = OpeningImportKinds.JobKind(c.Kind), Status = status, RequestedByUserId = _user.UserId,
            StartedAt = started, FinishedAt = now, CreatedAt = now, DurationMs = (int)Math.Min(int.MaxValue, clock.ElapsedMilliseconds),
            FileName = c.FileName is null ? null : OpeningRules.Trim(c.FileName, 200),
            OperationKey = c.OperationKey is null ? null : OpeningRules.Trim(c.OperationKey, 64),
            ScopeLabel = c.Kind is OpeningImportKinds.CustomerDues or OpeningImportKinds.SupplierDues
                ? "Opening dues, in the books of each row's shop entity (main shop when empty)"
                : c.Kind == OpeningImportKinds.OpeningStock
                    ? "Opening stock at each row's shop or godown (main shop when empty), valued at the row's unit cost"
                    : "Parties belong to the whole business",
        };
    }
}

/// <summary>Bulk-job lock shared with the catalog jobs (one bulk job at a time per business).</summary>
internal static class BulkGateAccess
{
    public const string BusyMessage = "Another import or export is running for this business. Try again in a minute.";

    public static async Task<bool> TryEnterAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var key = $"bulkjob:{tenantId}";
        return await db.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({key}, 0)) AS \"Value\"")
            .SingleAsync(ct);
    }
}

// ── Rules shared by preview and import ──────────────────────────────────────────────────────────────────────

public static class OpeningRules
{
    public const decimal MaxAmount = 10000000m;

    public sealed record Target(Guid PartyId, Guid? ShopId, Guid? LegalEntityId, string? OpeningBillNumber);

    public sealed class Plan
    {
        public OpeningPreview_Response Response { get; } = new();
        public Dictionary<int, OpeningRowInput> Inputs { get; } = new();
        public Dictionary<int, Target> Targets { get; } = new();
        public Dictionary<int, OpeningStockRules.StockTarget> StockTargets { get; } = new();   // W6-1b
    }

    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    public static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
    public static string? Gstin(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();
    /// <summary>Mobile as typed without spaces and dashes (no country code is added or removed).</summary>
    public static string? Mobile(string? s) => string.IsNullOrWhiteSpace(s) ? null : new string(s.Where(ch => !char.IsWhiteSpace(ch) && ch != '-').ToArray());
    private static string Fold(string? s) => (s ?? string.Empty).Trim().ToUpperInvariant();

    public static string BatchHash(string kind, List<OpeningRowInput> rows) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\n" + JsonSerializer.Serialize(rows.OrderBy(r => r.RowNumber)))));

    public static async Task<(string Message, string Code)?> CheckRequestAsync(
        IAppDbContext db, Guid tenantId, ICurrentUserContext user, string kind, List<OpeningRowInput> rows, CancellationToken ct)
    {
        if (!ShopScopeService.IsGroupWideRole(user.Role))
            return ("Only the owner can import opening data.", OpeningImportErrors.Forbidden);
        if (!OpeningImportKinds.All.Contains(kind))
            return ($"Choose what the file holds: {string.Join(", ", OpeningImportKinds.All)}.", OpeningImportErrors.Invalid);
        if (rows.Count == 0) return ("At least one row is required.", OpeningImportErrors.Invalid);
        var maxRows = int.Parse(await ShopSettings.ValueAsync(db, tenantId, null, "bulk.max_import_rows", ct), CultureInfo.InvariantCulture);
        if (rows.Count > maxRows) return ($"One import may have at most {maxRows} rows. Split the file.", OpeningImportErrors.Invalid);
        if (rows.Select(r => r.RowNumber).Distinct().Count() != rows.Count) return ("Each row needs its own row number.", OpeningImportErrors.Invalid);
        return null;
    }

    public static async Task<Plan> PlanAsync(IAppDbContext db, Guid tenantId, string kind, List<OpeningRowInput> rows, CancellationToken ct)
    {
        if (kind == OpeningImportKinds.OpeningStock) return await OpeningStockRules.PlanAsync(db, tenantId, rows, ct);   // W6-1b
        var plan = new Plan();
        var p = plan.Response;
        p.Kind = kind;
        p.BatchHash = BatchHash(kind, rows);
        p.TotalRows = rows.Count;

        var needCustomers = kind is OpeningImportKinds.Customers or OpeningImportKinds.CustomerDues;
        var needSuppliers = kind is OpeningImportKinds.Suppliers or OpeningImportKinds.SupplierDues;
        var customers = await db.Customers.AsNoTracking().Where(c => needCustomers && c.TenantId == tenantId)
            .Select(c => new { c.Id, c.Name, c.MobileNumber, c.IsActive }).ToListAsync(ct);
        var customerByMobile = customers.GroupBy(c => Mobile(c.MobileNumber) ?? string.Empty)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.IsActive).First());
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => needSuppliers && s.TenantId == tenantId)
            .Select(s => new { s.Id, s.Name, s.SupplierCode, Gstin = s.Contact != null ? s.Contact.Gstin : null }).ToListAsync(ct);
        var shops = await db.Shops.AsNoTracking().Where(s => s.TenantId == tenantId && s.IsActive)
            .Select(s => new { s.Id, s.Code, s.LegalEntityId }).ToListAsync(ct);
        var entities = await db.LegalEntities.AsNoTracking().Where(e => e.TenantId == tenantId).ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var main = await FinanceBooks.MainAsync(db, tenantId, ct);
        var seen = new HashSet<string>();
        var totals = new Dictionary<string, OpeningEntityTotal>();

        foreach (var r in rows.OrderBy(r => r.RowNumber))
        {
            plan.Inputs[r.RowNumber] = r;
            var res = new OpeningRowResult { RowNumber = r.RowNumber, Name = Clean(r.Name) };
            void Bad(string m) => res.Messages.Add(m);

            // ---- checks of the row itself ----
            string key;
            Guid? shopId = null, entityId = null;
            if (kind is OpeningImportKinds.Customers or OpeningImportKinds.Suppliers)
            {
                if (res.Name is null) Bad("Name is required.");
                else if (res.Name.Length > 200) Bad("Name must not exceed 200 characters.");
                if (Clean(r.Email) is { } email && (!email.Contains('@') || email.Length > 200)) Bad("Email is not valid.");
                if (Clean(r.Address) is { Length: > 500 }) Bad("Address must not exceed 500 characters.");
            }
            if (kind == OpeningImportKinds.Customers)
            {
                key = Mobile(r.Mobile) ?? string.Empty;
                if (key.Length == 0) Bad("Mobile number is required.");
                else if (key.Length > 20) Bad("Mobile number must not exceed 20 characters.");
            }
            else if (kind == OpeningImportKinds.Suppliers)
            {
                var gstin = Gstin(r.Gstin);
                if (gstin is not null && !OrganizationRules.GstinPattern().IsMatch(gstin)) Bad("GSTIN must be 15 characters: 2-digit state code followed by 13 letters or digits.");
                if (Clean(r.Mobile) is { Length: > 20 }) Bad("Phone must not exceed 20 characters.");
                if (Clean(r.Address) is { Length: > 300 }) Bad("Supplier address must not exceed 300 characters.");
                if (Clean(r.ContactPerson) is { Length: > 200 }) Bad("Contact person must not exceed 200 characters.");
                if (Clean(r.City) is { Length: > 100 } || Clean(r.State) is { Length: > 100 }) Bad("City and state must not exceed 100 characters.");
                if (Clean(r.Pincode) is { Length: > 10 }) Bad("Pincode must not exceed 10 characters.");
                key = gstin ?? Fold(r.Name);
            }
            else
            {
                key = kind == OpeningImportKinds.CustomerDues ? Mobile(r.Mobile) ?? string.Empty
                    : Clean(r.SupplierCode)?.ToUpperInvariant() ?? Gstin(r.Gstin) ?? Fold(r.Name);
                if (key.Length == 0) Bad(kind == OpeningImportKinds.CustomerDues ? "Mobile number of the customer is required." : "Supplier code, GSTIN or name is required.");
                if (r.Amount is not decimal amount) Bad("Amount is required.");
                else if (amount <= 0m) Bad("Amount must be greater than zero. Advances and credit balances are not imported here.");
                else if (decimal.Round(amount, 2) != amount) Bad("Amount cannot have more than 2 decimal places.");
                else if (amount > MaxAmount) Bad("Amount exceeds the permitted maximum.");
                if (r.AsOfDate is not DateOnly asOf) Bad("Balance-as-of date is required.");
                else if (asOf > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) Bad("Balance-as-of date cannot be in the future.");
                if (Clean(r.Reference) is { Length: > 100 }) Bad("Reference must not exceed 100 characters.");
                if (Clean(r.ShopCode) is { } code)
                {
                    var shop = shops.FirstOrDefault(s => string.Equals(s.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (shop is null) Bad($"Shop {code} was not found (or is not active).");
                    else { shopId = shop.Id; entityId = shop.LegalEntityId; }
                }
                else { shopId = main.ShopId; entityId = main.LegalEntityId; }
                res.Amount = r.Amount;
                res.EntityName = entityId is Guid e && entities.TryGetValue(e, out var en) ? en : "Business (no shops set up)";
            }
            res.Key = key;

            // ---- duplicate in the file (same party; for dues the same party and entity) ----
            var fileKey = kind is OpeningImportKinds.CustomerDues or OpeningImportKinds.SupplierDues ? $"{key}|{entityId}" : key;
            if (res.Messages.Count > 0) res.Status = OpeningRowStatus.Invalid;
            else if (!seen.Add(fileKey)) { res.Status = OpeningRowStatus.DuplicateInFile; Bad("The same party is on an earlier row of this file."); }

            // ---- against the saved data ----
            if (res.Status.Length == 0)
            {
                switch (kind)
                {
                    case OpeningImportKinds.Customers:
                        if (customerByMobile.TryGetValue(key, out var cust))
                        {
                            if (Fold(cust.Name) == Fold(r.Name)) res.Status = OpeningRowStatus.AlreadyImported;
                            else { res.Status = OpeningRowStatus.Conflict; Bad($"Mobile {key} already belongs to customer '{cust.Name}'. Nothing was changed."); }
                        }
                        else res.Status = OpeningRowStatus.New;
                        break;
                    case OpeningImportKinds.Suppliers:
                    {
                        var gstin = Gstin(r.Gstin);
                        var byGstin = gstin is null ? null : suppliers.FirstOrDefault(s => Gstin(s.Gstin) == gstin);
                        var byName = suppliers.FirstOrDefault(s => Fold(s.Name) == Fold(r.Name));
                        if (byGstin is not null)
                        {
                            if (Fold(byGstin.Name) == Fold(r.Name)) res.Status = OpeningRowStatus.AlreadyImported;
                            else { res.Status = OpeningRowStatus.Conflict; Bad($"GSTIN {gstin} already belongs to supplier '{byGstin.Name}' ({byGstin.SupplierCode}). Nothing was changed."); }
                        }
                        else if (byName is not null)
                        {
                            if (gstin is null || Gstin(byName.Gstin) is null) res.Status = OpeningRowStatus.AlreadyImported;
                            else { res.Status = OpeningRowStatus.Conflict; Bad($"Supplier '{byName.Name}' ({byName.SupplierCode}) is saved with another GSTIN. Nothing was changed."); }
                        }
                        else res.Status = OpeningRowStatus.New;
                        break;
                    }
                    case OpeningImportKinds.CustomerDues:
                    {
                        if (!customerByMobile.TryGetValue(key, out var party) || !party.IsActive)
                        { res.Status = OpeningRowStatus.Invalid; Bad($"No active customer with mobile {key}. Import the customers first."); break; }
                        res.Name ??= party.Name;
                        var active = await CustomerOpeningBalanceAccess.ActiveAsync(db, tenantId, party.Id, entityId, ct);
                        if (active is null) { res.Status = OpeningRowStatus.New; plan.Targets[r.RowNumber] = new Target(party.Id, shopId, entityId, null); }
                        else if (active.AmountDelta == r.Amount && DateOnly.FromDateTime(active.PostedAt) == r.AsOfDate) res.Status = OpeningRowStatus.AlreadyImported;
                        else { res.Status = OpeningRowStatus.Conflict; Bad($"This customer already has an opening due of {active.AmountDelta.ToString("0.00", CultureInfo.InvariantCulture)} as of {active.PostedAt:yyyy-MM-dd} in these books. Reverse it first to correct it."); }
                        break;
                    }
                    default:
                    {
                        var code = Clean(r.SupplierCode)?.ToUpperInvariant();
                        var gstin = Gstin(r.Gstin);
                        var party = code is not null ? suppliers.FirstOrDefault(s => s.SupplierCode.ToUpperInvariant() == code)
                            : gstin is not null ? suppliers.FirstOrDefault(s => Gstin(s.Gstin) == gstin)
                            : suppliers.Where(s => Fold(s.Name) == Fold(r.Name)).ToList() is { Count: 1 } one ? one[0] : null;
                        if (party is null)
                        { res.Status = OpeningRowStatus.Invalid; Bad("Supplier not found (or the name matches more than one supplier). Import the suppliers first or give the supplier code."); break; }
                        res.Name ??= party.Name;
                        var existing = await OpeningSupplierDues.ActiveAsync(db, tenantId, party.Id, entityId, ct);
                        if (existing is null)
                        {
                            var shopCode = shops.FirstOrDefault(s => s.Id == shopId)?.Code ?? "MAIN";
                            var number = $"{OpeningSupplierDues.Prefix}{shopCode.ToUpperInvariant()}";
                            var n = 1;
                            while (await db.SupplierBills.AnyAsync(b => b.TenantId == tenantId && b.SupplierId == party.Id && b.BillNumber == number && b.State != SupplierBillState.Voided, ct))
                                number = $"{OpeningSupplierDues.Prefix}{shopCode.ToUpperInvariant()}-{++n}";
                            res.Status = OpeningRowStatus.New;
                            plan.Targets[r.RowNumber] = new Target(party.Id, shopId, entityId, number);
                        }
                        else if (existing.Amount == r.Amount && existing.BillDate == r.AsOfDate) res.Status = OpeningRowStatus.AlreadyImported;
                        else { res.Status = OpeningRowStatus.Conflict; Bad($"This supplier already has an opening due of {existing.Amount.ToString("0.00", CultureInfo.InvariantCulture)} as of {existing.BillDate:yyyy-MM-dd} in these books ({existing.BillNumber}). Nothing was changed."); }
                        break;
                    }
                }
            }

            if (res.EntityName is not null && res.Amount is decimal a && res.Status is OpeningRowStatus.New or OpeningRowStatus.AlreadyImported)
            {
                var tKey = entityId?.ToString() ?? "none";
                if (!totals.TryGetValue(tKey, out var t)) totals[tKey] = t = new OpeningEntityTotal { LegalEntityId = entityId, EntityName = res.EntityName };
                if (res.Status == OpeningRowStatus.New) { t.NewRows++; t.NewAmount += a; }
                else { t.AlreadyImportedRows++; t.AlreadyImportedAmount += a; }
            }
            p.Rows.Add(res);
        }

        p.NewRows = p.Rows.Count(x => x.Status == OpeningRowStatus.New);
        p.AlreadyImportedRows = p.Rows.Count(x => x.Status == OpeningRowStatus.AlreadyImported);
        p.ConflictRows = p.Rows.Count(x => x.Status == OpeningRowStatus.Conflict);
        p.InvalidRows = p.Rows.Count(x => x.Status == OpeningRowStatus.Invalid);
        p.DuplicateRows = p.Rows.Count(x => x.Status == OpeningRowStatus.DuplicateInFile);
        p.EntityTotals = totals.Values.OrderBy(t => t.EntityName).ToList();
        return plan;
    }
}

/// <summary>Access to the C4 rule "one active opening due per customer per entity" from this feature.</summary>
public static class CustomerOpeningBalanceAccess
{
    public static Task<BoutiquePOS.Domain.Entities.Customer.CustomerLedger?> ActiveAsync(IAppDbContext db, Guid tenantId, Guid customerId, Guid? legalEntityId, CancellationToken ct) =>
        PostCustomerOpeningBalance_Handler.ActiveOpeningAsync(db, tenantId, customerId, ct, legalEntityId);
}

/// <summary>Opening supplier dues: posted bills numbered OPENING-..., not voided, in an entity's books.</summary>
public static class OpeningSupplierDues
{
    public const string Prefix = "OPENING-";

    public sealed record Due(Guid SupplierBillId, string BillNumber, decimal Amount, DateOnly BillDate);

    public static async Task<Due?> ActiveAsync(IAppDbContext db, Guid tenantId, Guid supplierId, Guid? legalEntityId, CancellationToken ct)
    {
        var billIds = await db.SupplierLedgers.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.SupplierId == supplierId && l.LegalEntityId == legalEntityId
                        && l.MovementType == SupplierLedgerMovementType.BillPosted)
            .Select(l => l.ReferenceId).ToListAsync(ct);
        return await db.SupplierBills.AsNoTracking()
            .Where(b => b.TenantId == tenantId && billIds.Contains(b.Id) && b.State != SupplierBillState.Voided
                        && b.PurchaseOrderId == null && b.BillNumber.StartsWith(Prefix))
            .OrderBy(b => b.CreatedAt)
            .Select(b => new Due(b.Id, b.BillNumber, b.GrandTotal, b.BillDate))
            .FirstOrDefaultAsync(ct);
    }
}
