using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Documents;
using BoutiquePOS.Application.Features.Purchasing;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Documents;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierDocuments;

// W3 slice 5 (NR-13, NR-24; DOC-11..15, DOC-18, OPS-09; check W3-03): supplier invoice files taken in
// for human review. Rules:
//   - Only PDF, PNG and JPEG, checked by the file's first bytes (not the name); size and PDF page
//     limits come from settings (documents.max_file_mb, documents.max_pages).
//   - The SHA-256 of the bytes is kept; the same file again returns the first document (duplicate).
//   - Taking in, reading and editing the draft create no stock and no money.
//   - A draft is approved for one exact version; any edit after that needs a new approval.
//   - Posting uses the normal direct-purchase posting, once: the document row is locked and the
//     posting key is fixed per document, so a retry or a second click returns the same result.
//   - Every step is written to the document's processing log (no file content, no amounts).
public static class SupplierDocumentErrors
{
    public const string Invalid = "document_invalid";
    public const string TooLarge = "document_too_large";
    public const string NotFound = "document_not_found";
    public const string StaleVersion = "draft_version_changed";
    public const string NotApproved = "draft_not_approved";
    public const string AlreadyPosted = "document_already_posted";
    public const string Rejected = "document_rejected";
    public const string KeyConflict = "operation_key_conflict";
}

// ── Draft (what a human reviews and approves) ─────────────────────────────────────────────────

public class SupplierDocumentDraftLine
{
    public string? SupplierItemText { get; set; }   // as printed on the supplier's bill
    public Guid? ProductVariantId { get; set; }      // our item (must be set before approval)
    public string? ProductLabel { get; set; }        // display only: our item's name and SKU when chosen
    public int Quantity { get; set; }
    public int FreeQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineDiscountAmount { get; set; }
    public decimal TaxRate { get; set; }             // % as printed (18 = 18%)
    public decimal TaxAmount { get; set; }
}

public class SupplierDocumentDraft
{
    public Guid? SupplierId { get; set; }
    public string? BillNumber { get; set; }
    public DateOnly? BillDate { get; set; }
    public StockLocationKind? ReceivingKind { get; set; }
    public Guid? ReceivingLocationId { get; set; }
    public decimal BillDiscountAmount { get; set; }
    public decimal FreightAmount { get; set; }
    public decimal OtherChargesAmount { get; set; }
    public decimal RoundingAmount { get; set; }
    /// <summary>W3 slice 8: the total printed on the supplier's bill (read or typed); must agree with the server total.</summary>
    public decimal? PrintedTotal { get; set; }
    public string? Remarks { get; set; }
    public List<SupplierDocumentDraftLine> Lines { get; set; } = new();
    /// <summary>Fields the reading step was not sure about (for example "lines[2].unitCost"); shown to the reviewer.</summary>
    public List<string> UncertainFields { get; set; } = new();
}

public class SupplierDocumentEventItem
{
    public DateTime OccurredAt { get; set; }
    public string Event { get; set; } = string.Empty;
    public string? Message { get; set; }
    public int? DurationMs { get; set; }
    public int? DraftVersion { get; set; }
}

public class SupplierDocument_Response
{
    public Guid DocumentId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int? PageCount { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string ExtractionMethod { get; set; } = string.Empty;
    public int DraftVersion { get; set; }
    public int? ApprovedVersion { get; set; }
    public SupplierDocumentDraft Draft { get; set; } = new();
    public Guid? PostedPurchaseOrderId { get; set; }
    public Guid? PostedSupplierBillId { get; set; }
    public string? RejectedReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsDuplicate { get; set; }
    public string? ExtractedText { get; set; }      // W3 slice 6 (detail only)
    public Guid? TemplateId { get; set; }
    public int? TemplateVersion { get; set; }
    public string? TemplateName { get; set; }
    public string? TextSource { get; set; }                     // W3 slice 7: PdfText | Ocr
    public List<string> UnsureWords { get; set; } = new();      // W3 slice 7: OCR words it was not sure of
    public bool ProviderEnabled { get; set; }                   // W3 slice 9: the optional provider is switched on
    public List<string> Problems { get; set; } = new();
    public List<SupplierDocumentEventItem> Events { get; set; } = new();
}

internal static class SupplierDocumentRules
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static SupplierDocumentDraft ReadDraft(string json) =>
        JsonSerializer.Deserialize<SupplierDocumentDraft>(string.IsNullOrWhiteSpace(json) ? "{}" : json, Json) ?? new SupplierDocumentDraft();

    public static string WriteDraft(SupplierDocumentDraft draft) => JsonSerializer.Serialize(draft, Json);

    public static async Task<int> SettingAsync(IAppDbContext db, Guid tenantId, string key, CancellationToken ct) =>
        int.TryParse(await SettingTextAsync(db, tenantId, key, ct), out var n) ? n : 0;

    public static async Task<string?> SettingTextAsync(IAppDbContext db, Guid tenantId, string key, CancellationToken ct)
    {
        var value = await db.ConfigurationValues.AsNoTracking()
            .Where(v => v.TenantId == tenantId && v.Key == key && v.Level == ConfigLevel.Group && v.ScopeId == Guid.Empty && v.IsCurrent)
            .Select(v => v.Value).FirstOrDefaultAsync(ct);
        return value ?? SettingRegistry.Default.Find(key)?.DefaultValue;
    }

    /// <summary>File kind from its first bytes: application/pdf, image/png, image/jpeg, or null.</summary>
    public static string? Sniff(byte[] bytes)
    {
        if (bytes.Length >= 5 && bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46 && bytes[4] == 0x2D) return "application/pdf";
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A) return "image/png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return "image/jpeg";
        return null;
    }

    private static readonly Regex PageMarker = new(@"/Type\s*/Page(?![s\w])", RegexOptions.Compiled, TimeSpan.FromSeconds(2));

    /// <summary>Rough PDF page count (page objects in the file). Bounded by the size limit and a regex timeout.</summary>
    public static int PdfPages(byte[] bytes)
    {
        try { return Math.Max(1, PageMarker.Matches(Encoding.Latin1.GetString(bytes)).Count); }
        catch (RegexMatchTimeoutException) { return int.MaxValue; }   // too slow to read: treated as too many pages
    }

    public static string SafeName(string? name)
    {
        var bare = Path.GetFileName((name ?? string.Empty).Replace('\\', '/').Split('/').Last());
        var clean = Regex.Replace(bare, @"[^A-Za-z0-9 ._()-]", "_").Trim();
        if (clean.Length == 0) clean = "document";
        return clean.Length <= 200 ? clean : clean[..200];
    }

    /// <summary>Drops unsaved, rolled-back changes so the next save writes only what follows.</summary>
    public static void ForgetChanges(IAppDbContext db)
    {
        if (db is DbContext context) context.ChangeTracker.Clear();
    }

    private static readonly object ClockLock = new();
    private static DateTime _lastLogTime;

    /// <summary>Log times always move forward (1 microsecond apart at least), so the log keeps its order.</summary>
    private static DateTime NextLogTime()
    {
        lock (ClockLock)
        {
            var now = DateTime.UtcNow;
            _lastLogTime = now > _lastLogTime.AddTicks(10) ? now : _lastLogTime.AddTicks(10);
            return _lastLogTime;
        }
    }

    public static void Log(IAppDbContext db, SupplierDocument doc, string evt, Guid? userId, string? message = null, int? durationMs = null) =>
        db.SupplierDocumentEvents.Add(new SupplierDocumentEvent
        {
            TenantId = doc.TenantId, SupplierDocumentId = doc.Id, Event = evt,
            Message = message is null ? null : message.Length <= 500 ? message : message[..500],
            DurationMs = durationMs, DraftVersion = doc.DraftVersion, UserId = userId, OccurredAt = NextLogTime(),
        });

    /// <summary>Bill total of a draft, as the server works it out (the same parts as a posted bill).</summary>
    public static decimal DraftTotal(SupplierDocumentDraft d) =>
        d.Lines.Sum(l => Math.Round(l.Quantity * l.UnitCost, 2, MidpointRounding.AwayFromZero) - l.LineDiscountAmount + l.TaxAmount)
        - d.BillDiscountAmount + d.FreightAmount + d.OtherChargesAmount + d.RoundingAmount;

    /// <summary>What must be fixed before the draft can be approved (empty = ready).</summary>
    public static async Task<List<string>> ProblemsAsync(IAppDbContext db, Guid tenantId, SupplierDocumentDraft d, CancellationToken ct)
    {
        var problems = new List<string>();
        if (d.SupplierId is not Guid supplierId) problems.Add("Choose the supplier.");
        else if (!await db.Suppliers.AsNoTracking().AnyAsync(s => s.TenantId == tenantId && s.Id == supplierId && s.IsActive, ct))
            problems.Add("The supplier was not found or is not active.");
        if (string.IsNullOrWhiteSpace(d.BillNumber)) problems.Add("Enter the supplier's bill number.");
        if (d.BillDate is null) problems.Add("Enter the bill date.");
        if (d.Lines.Count == 0) problems.Add("Add at least one item.");
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var name = string.IsNullOrWhiteSpace(l.SupplierItemText) ? $"Line {i + 1}" : $"Line {i + 1} ({l.SupplierItemText})";
            if (l.ProductVariantId is null) problems.Add($"{name}: choose our item (not matched yet).");
            if (l.Quantity <= 0) problems.Add($"{name}: quantity must be above zero.");
            if (l.UnitCost <= 0m) problems.Add($"{name}: cost must be above zero.");
        }
        var variantIds = d.Lines.Where(l => l.ProductVariantId.HasValue).Select(l => l.ProductVariantId!.Value).ToList();
        if (variantIds.Count != variantIds.Distinct().Count()) problems.Add("An item is on the draft more than once.");
        if (d.PrintedTotal is decimal printed && printed != DraftTotal(d))
            problems.Add($"The bill total printed ({printed:0.00}) is not the total of the draft ({DraftTotal(d):0.00}). Correct the lines or the printed total.");
        if (d.UncertainFields.Count > 0) problems.Add($"Check the uncertain fields first ({string.Join(", ", d.UncertainFields.Take(5))}).");
        if (d.SupplierId is Guid sid && !string.IsNullOrWhiteSpace(d.BillNumber))
        {
            var number = d.BillNumber.Trim();
            if (await db.SupplierBills.AsNoTracking().AnyAsync(b => b.TenantId == tenantId && b.SupplierId == sid && b.BillNumber == number && b.State != SupplierBillState.Voided, ct))
                problems.Add($"Bill {number} of this supplier is already recorded (duplicate).");
        }
        return problems;
    }

    public static async Task<SupplierDocument_Response> ToResponseAsync(IAppDbContext db, SupplierDocument doc, bool withEvents, CancellationToken ct, bool isDuplicate = false)
    {
        var draft = ReadDraft(doc.DraftJson);
        var response = new SupplierDocument_Response
        {
            DocumentId = doc.Id, FileName = doc.FileName, ContentType = doc.ContentType, SizeBytes = doc.SizeBytes, PageCount = doc.PageCount,
            Sha256 = doc.Sha256, Status = doc.Status.ToString(), ExtractionMethod = doc.ExtractionMethod, DraftVersion = doc.DraftVersion,
            ApprovedVersion = doc.ApprovedVersion, Draft = draft, PostedPurchaseOrderId = doc.PostedPurchaseOrderId,
            PostedSupplierBillId = doc.PostedSupplierBillId, RejectedReason = doc.RejectedReason, CreatedAt = doc.CreatedAt, IsDuplicate = isDuplicate,
        };
        if (doc.Status is SupplierDocumentStatus.ReviewRequired or SupplierDocumentStatus.Approved)
            response.Problems = await ProblemsAsync(db, doc.TenantId, draft, ct);
        if (withEvents)
        {
            response.ExtractedText = doc.ExtractedText;
            response.ProviderEnabled = await db.ExtractionProviderSettings.AsNoTracking().AnyAsync(s => s.TenantId == doc.TenantId && s.IsEnabled, ct);
            if (doc.TemplateId is Guid templateId)
                response.TemplateName = await db.SupplierDocumentTemplates.AsNoTracking().Where(t => t.Id == templateId).Select(t => t.Name).FirstOrDefaultAsync(ct);
        }
        response.TemplateId = doc.TemplateId;
        response.TextSource = doc.TextSource;
        response.UnsureWords = DocumentReader.UnsureWords(doc);
        response.TemplateVersion = doc.TemplateVersion;
        if (withEvents)
            response.Events = await db.SupplierDocumentEvents.AsNoTracking()
                .Where(e => e.TenantId == doc.TenantId && e.SupplierDocumentId == doc.Id)
                .OrderBy(e => e.OccurredAt)
                .Select(e => new SupplierDocumentEventItem { OccurredAt = e.OccurredAt, Event = e.Event, Message = e.Message, DurationMs = e.DurationMs, DraftVersion = e.DraftVersion })
                .ToListAsync(ct);
        return response;
    }
}

// ── Take in a file ─────────────────────────────────────────────────────────────────────────────

public class TakeInSupplierDocument_Command : IRequest<Result<SupplierDocument_Response>>
{
    public string FileName { get; set; } = string.Empty;
    public byte[] Content { get; set; } = Array.Empty<byte>();
}

public class TakeInSupplierDocument_Handler : IRequestHandler<TakeInSupplierDocument_Command, Result<SupplierDocument_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IPdfTextReader _reader;
    private readonly IOcrEngine _ocr;
    public TakeInSupplierDocument_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IPdfTextReader reader, IOcrEngine ocr)
    { _db = db; _tenant = tenant; _user = user; _reader = reader; _ocr = ocr; }

    public async Task<Result<SupplierDocument_Response>> Handle(TakeInSupplierDocument_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var watch = Stopwatch.StartNew();
        static Result<SupplierDocument_Response> Fail(string m, string code) => Result<SupplierDocument_Response>.Failure(m, code);

        if (c.Content.Length == 0) return Fail("The file is empty.", SupplierDocumentErrors.Invalid);
        var maxMb = await SupplierDocumentRules.SettingAsync(_db, tenantId, "documents.max_file_mb", ct);
        if (c.Content.LongLength > maxMb * 1024L * 1024L)
            return Fail($"The file is larger than {maxMb} MB.", SupplierDocumentErrors.TooLarge);
        var kind = SupplierDocumentRules.Sniff(c.Content);
        if (kind is null) return Fail("Only PDF, PNG and JPEG files can be taken in.", SupplierDocumentErrors.Invalid);
        int? pages = kind == "application/pdf" ? SupplierDocumentRules.PdfPages(c.Content) : 1;
        var maxPages = await SupplierDocumentRules.SettingAsync(_db, tenantId, "documents.max_pages", ct);
        if (pages > maxPages) return Fail($"The PDF has more than {maxPages} pages.", SupplierDocumentErrors.TooLarge);

        var sha = Convert.ToHexString(SHA256.HashData(c.Content)).ToLowerInvariant();
        var existing = await _db.SupplierDocuments.FirstOrDefaultAsync(d => d.TenantId == tenantId && d.Sha256 == sha, ct);
        if (existing is not null)
        {
            SupplierDocumentRules.Log(_db, existing, "DuplicateFile", _user.UserId, "The same file was sent again; the first document is returned.");
            await _db.SaveChangesAsync(ct);
            return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, existing, true, ct, isDuplicate: true));
        }

        var now = DateTime.UtcNow;
        var doc = new SupplierDocument
        {
            TenantId = tenantId, FileName = SupplierDocumentRules.SafeName(c.FileName), ContentType = kind, SizeBytes = c.Content.LongLength,
            PageCount = pages, Sha256 = sha, Status = SupplierDocumentStatus.ReviewRequired, ExtractionMethod = "Manual",
            DraftJson = SupplierDocumentRules.WriteDraft(new SupplierDocumentDraft()), DraftVersion = 1,
            UploadedByUserId = _user.UserId, CreatedAt = now,
        };
        _db.SupplierDocuments.Add(doc);
        _db.SupplierDocumentFiles.Add(new SupplierDocumentFile { TenantId = tenantId, SupplierDocumentId = doc.Id, Content = c.Content, CreatedAt = now });
        SupplierDocumentRules.Log(_db, doc, "Received", _user.UserId, $"{kind}, {c.Content.LongLength} bytes, {pages} page(s)", (int)watch.ElapsedMilliseconds);
        // W3 slice 6: read the PDF text layer here (bounded) and, if exactly one active template matches,
        // fill the draft from it. Still "Needs review": a person checks and approves it.
        var text = await DocumentReader.EnsureTextAsync(_db, _reader, _ocr, doc, _user.UserId, ct, c.Content);
        var template = text is null ? null : await DocumentReader.FindTemplateAsync(_db, tenantId, text, ct);
        if (template is not null && text is not null)
            await DocumentReader.ApplyAsync(_db, doc, template, text, _user.UserId, ct);
        else
            SupplierDocumentRules.Log(_db, doc, "ManualEntry", _user.UserId,
                text is null ? "No text could be read: type the draft by hand." : "No single template matches this file: type the draft by hand or choose a template.");
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two uploads of the same file at once: the unique index keeps one; return it.
            SupplierDocumentRules.ForgetChanges(_db);
            var first = await _db.SupplierDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.TenantId == tenantId && d.Sha256 == sha, ct);
            if (first is null) throw;
            return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, first, true, ct, isDuplicate: true));
        }
        return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));
    }
}

// ── Read ───────────────────────────────────────────────────────────────────────────────────────

public class GetSupplierDocument_Query : IRequest<Result<SupplierDocument_Response>>
{
    public Guid DocumentId { get; set; }
}

public class GetSupplierDocument_Handler : IRequestHandler<GetSupplierDocument_Query, Result<SupplierDocument_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public GetSupplierDocument_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<SupplierDocument_Response>> Handle(GetSupplierDocument_Query q, CancellationToken ct)
    {
        var doc = await _db.SupplierDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.TenantId == _tenant.TenantId && d.Id == q.DocumentId, ct);
        return doc is null
            ? Result<SupplierDocument_Response>.Failure("Document not found.", SupplierDocumentErrors.NotFound)
            : Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));
    }
}

public class ListSupplierDocuments_Query : IRequest<Result<ListSupplierDocuments_Response>>
{
    public SupplierDocumentStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public class SupplierDocumentListItem
{
    public Guid DocumentId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string ExtractionMethod { get; set; } = string.Empty;
    public int DraftVersion { get; set; }
    public string? BillNumber { get; set; }
    public DateTime CreatedAt { get; set; }
    // W3 slice 8: review queue figures from the saved draft
    public int LineCount { get; set; }
    public int NotMatchedCount { get; set; }
    public int ToCheckCount { get; set; }
}

public class ListSupplierDocuments_Response
{
    public List<SupplierDocumentListItem> Items { get; set; } = new();
    /// <summary>W3 slice 8: how many documents are in each status (all, not only this page).</summary>
    public Dictionary<string, int> StatusCounts { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class ListSupplierDocuments_Handler : IRequestHandler<ListSupplierDocuments_Query, Result<ListSupplierDocuments_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public ListSupplierDocuments_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<ListSupplierDocuments_Response>> Handle(ListSupplierDocuments_Query q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var query = _db.SupplierDocuments.AsNoTracking().Where(d => d.TenantId == _tenant.TenantId);
        if (q.Status is SupplierDocumentStatus status) query = query.Where(d => d.Status == status);
        var total = await query.CountAsync(ct);
        // W3 slice 8: the review queue ("Needs review") is worked oldest first; other lists newest first.
        var ordered = q.Status == SupplierDocumentStatus.ReviewRequired ? query.OrderBy(d => d.CreatedAt) : query.OrderByDescending(d => d.CreatedAt);
        var rows = await ordered.Skip((page - 1) * size).Take(size)
            .Select(d => new { d.Id, d.FileName, d.Status, d.ExtractionMethod, d.DraftVersion, d.DraftJson, d.CreatedAt })
            .ToListAsync(ct);
        return Result<ListSupplierDocuments_Response>.Success(new ListSupplierDocuments_Response
        {
            Items = rows.Select(r =>
            {
                var d = SupplierDocumentRules.ReadDraft(r.DraftJson);
                return new SupplierDocumentListItem
                {
                    DocumentId = r.Id, FileName = r.FileName, Status = r.Status.ToString(), ExtractionMethod = r.ExtractionMethod,
                    DraftVersion = r.DraftVersion, BillNumber = d.BillNumber, CreatedAt = r.CreatedAt,
                    LineCount = d.Lines.Count, NotMatchedCount = d.Lines.Count(l => l.ProductVariantId is null), ToCheckCount = d.UncertainFields.Count,
                };
            }).ToList(),
            StatusCounts = (await _db.SupplierDocuments.AsNoTracking().Where(x => x.TenantId == _tenant.TenantId)
                    .GroupBy(x => x.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
                .ToDictionary(x => x.Key.ToString(), x => x.Count),
            TotalCount = total, Page = page, PageSize = size,
        });
    }
}

public class GetSupplierDocumentFile_Query : IRequest<Result<(string ContentType, string FileName, byte[] Content)>>
{
    public Guid DocumentId { get; set; }
}

public class GetSupplierDocumentFile_Handler : IRequestHandler<GetSupplierDocumentFile_Query, Result<(string ContentType, string FileName, byte[] Content)>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public GetSupplierDocumentFile_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<(string ContentType, string FileName, byte[] Content)>> Handle(GetSupplierDocumentFile_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var doc = await _db.SupplierDocuments.AsNoTracking().Where(d => d.TenantId == tenantId && d.Id == q.DocumentId)
            .Select(d => new { d.ContentType, d.FileName }).FirstOrDefaultAsync(ct);
        var file = await _db.SupplierDocumentFiles.AsNoTracking().Where(f => f.TenantId == tenantId && f.SupplierDocumentId == q.DocumentId)
            .Select(f => f.Content).FirstOrDefaultAsync(ct);
        return doc is null || file is null
            ? Result<(string, string, byte[])>.Failure("Document not found.", SupplierDocumentErrors.NotFound)
            : Result<(string, string, byte[])>.Success((doc.ContentType, doc.FileName, file));
    }
}

// ── Edit, approve, reject ──────────────────────────────────────────────────────────────────────

public class SaveSupplierDocumentDraft_Command : IRequest<Result<SupplierDocument_Response>>
{
    public Guid DocumentId { get; set; }
    public int ExpectedVersion { get; set; }
    public SupplierDocumentDraft Draft { get; set; } = new();
}

public class SaveSupplierDocumentDraft_Handler : IRequestHandler<SaveSupplierDocumentDraft_Command, Result<SupplierDocument_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    public SaveSupplierDocumentDraft_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<SupplierDocument_Response>> Handle(SaveSupplierDocumentDraft_Command c, CancellationToken ct)
    {
        static Result<SupplierDocument_Response> Fail(string m, string code) => Result<SupplierDocument_Response>.Failure(m, code);
        var d = c.Draft;
        if (d.Lines.Count > 100) return Fail("A draft can have at most 100 lines.", SupplierDocumentErrors.Invalid);
        if (d.BillNumber is { Length: > 100 } || d.Remarks is { Length: > 500 } || d.Lines.Any(l => l.SupplierItemText is { Length: > 200 } || l.ProductLabel is { Length: > 300 })
            || d.UncertainFields.Count > 200 || d.UncertainFields.Any(f => f.Length > 100))
            return Fail("A text field is too long.", SupplierDocumentErrors.Invalid);
        if (d.Lines.Any(l => l.Quantity < 0 || l.FreeQuantity < 0 || l.UnitCost < 0m || l.LineDiscountAmount < 0m || l.TaxRate < 0m || l.TaxRate > 100m || l.TaxAmount < 0m)
            || d.BillDiscountAmount < 0m || d.FreightAmount < 0m || d.OtherChargesAmount < 0m || d.RoundingAmount < -1m || d.RoundingAmount > 1m || d.PrintedTotal < 0m)
            return Fail("Amounts and quantities cannot be below zero (rounding between -1.00 and 1.00).", SupplierDocumentErrors.Invalid);
        if (d.ReceivingKind.HasValue != d.ReceivingLocationId.HasValue)
            return Fail("Choose both the kind and the place receiving the goods, or neither.", SupplierDocumentErrors.Invalid);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var doc = await _db.SupplierDocuments
            .FromSqlInterpolated($@"SELECT * FROM supplier_documents WHERE ""TenantId"" = {_tenant.TenantId} AND ""Id"" = {c.DocumentId} FOR UPDATE")
            .IgnoreQueryFilters().FirstOrDefaultAsync(ct);
        if (doc is null) return Fail("Document not found.", SupplierDocumentErrors.NotFound);
        if (doc.Status == SupplierDocumentStatus.Posted) return Fail("This document is already posted; it cannot change.", SupplierDocumentErrors.AlreadyPosted);
        if (doc.Status == SupplierDocumentStatus.Rejected) return Fail("This document was rejected.", SupplierDocumentErrors.Rejected);
        if (doc.DraftVersion != c.ExpectedVersion)
            return Fail($"The draft was changed by someone else (now version {doc.DraftVersion}). Reload it first.", SupplierDocumentErrors.StaleVersion);

        var wasApproved = doc.Status == SupplierDocumentStatus.Approved;
        d.BillNumber = d.BillNumber?.Trim();
        doc.DraftJson = SupplierDocumentRules.WriteDraft(d);
        doc.DraftVersion += 1;
        doc.Status = SupplierDocumentStatus.ReviewRequired;
        doc.ApprovedVersion = null;
        doc.ApprovedByUserId = null;
        doc.ApprovedAt = null;
        doc.UpdatedAt = DateTime.UtcNow;
        SupplierDocumentRules.Log(_db, doc, "DraftSaved", _user.UserId, $"{d.Lines.Count} line(s)");
        if (wasApproved)
            SupplierDocumentRules.Log(_db, doc, "ApprovalCleared", _user.UserId, "The draft changed after approval; it must be approved again.");
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));
    }
}

public class ApproveSupplierDocument_Command : IRequest<Result<SupplierDocument_Response>>
{
    public Guid DocumentId { get; set; }
    public int Version { get; set; }
}

public class ApproveSupplierDocument_Handler : IRequestHandler<ApproveSupplierDocument_Command, Result<SupplierDocument_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    public ApproveSupplierDocument_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<SupplierDocument_Response>> Handle(ApproveSupplierDocument_Command c, CancellationToken ct)
    {
        static Result<SupplierDocument_Response> Fail(string m, string code) => Result<SupplierDocument_Response>.Failure(m, code);
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var doc = await _db.SupplierDocuments
            .FromSqlInterpolated($@"SELECT * FROM supplier_documents WHERE ""TenantId"" = {_tenant.TenantId} AND ""Id"" = {c.DocumentId} FOR UPDATE")
            .IgnoreQueryFilters().FirstOrDefaultAsync(ct);
        if (doc is null) return Fail("Document not found.", SupplierDocumentErrors.NotFound);
        if (doc.Status == SupplierDocumentStatus.Posted) return Fail("This document is already posted.", SupplierDocumentErrors.AlreadyPosted);
        if (doc.Status == SupplierDocumentStatus.Rejected) return Fail("This document was rejected.", SupplierDocumentErrors.Rejected);
        if (doc.DraftVersion != c.Version)
            return Fail($"You are approving version {c.Version}, but the draft is now version {doc.DraftVersion}. Review it again.", SupplierDocumentErrors.StaleVersion);

        var problems = await SupplierDocumentRules.ProblemsAsync(_db, doc.TenantId, SupplierDocumentRules.ReadDraft(doc.DraftJson), ct);
        if (problems.Count > 0) return Fail("The draft is not ready: " + string.Join(" ", problems), SupplierDocumentErrors.Invalid);

        doc.Status = SupplierDocumentStatus.Approved;
        doc.ApprovedVersion = doc.DraftVersion;
        doc.ApprovedByUserId = _user.UserId;
        doc.ApprovedAt = DateTime.UtcNow;
        doc.UpdatedAt = DateTime.UtcNow;
        SupplierDocumentRules.Log(_db, doc, "Approved", _user.UserId, $"Draft version {doc.DraftVersion} approved for posting.");

        // W3 slice 6 (DOC-13): a person matched these bill texts to our items; remember new ones for this
        // supplier. An existing alias is never changed here (ON CONFLICT DO NOTHING).
        var approvedDraft = SupplierDocumentRules.ReadDraft(doc.DraftJson);
        var learned = 0;
        foreach (var line in approvedDraft.Lines.Where(l => l.ProductVariantId.HasValue))
        {
            var text = DocumentReading.NormaliseItemText(line.SupplierItemText);
            if (text.Length == 0 || approvedDraft.SupplierId is not Guid supplierId) continue;
            var now = DateTime.UtcNow;
            learned += await _db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO supplier_item_aliases (""Id"", ""TenantId"", ""SupplierId"", ""SupplierItemText"", ""ProductVariantId"", ""Source"", ""CreatedByUserId"", ""CreatedAt"")
                VALUES ({Guid.NewGuid()}, {doc.TenantId}, {supplierId}, {text}, {line.ProductVariantId!.Value}, {"Learned"}, {_user.UserId}, {now})
                ON CONFLICT (""TenantId"", ""SupplierId"", ""SupplierItemText"") DO NOTHING", ct);
        }
        if (learned > 0)
            SupplierDocumentRules.Log(_db, doc, "AliasesLearned", _user.UserId, $"{learned} new item match(es) remembered for this supplier.");
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));
    }
}

public class RejectSupplierDocument_Command : IRequest<Result<SupplierDocument_Response>>
{
    public Guid DocumentId { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class RejectSupplierDocument_Handler : IRequestHandler<RejectSupplierDocument_Command, Result<SupplierDocument_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    public RejectSupplierDocument_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<SupplierDocument_Response>> Handle(RejectSupplierDocument_Command c, CancellationToken ct)
    {
        static Result<SupplierDocument_Response> Fail(string m, string code) => Result<SupplierDocument_Response>.Failure(m, code);
        var reason = c.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > 300) return Fail("Give a reason (up to 300 characters).", SupplierDocumentErrors.Invalid);
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var doc = await _db.SupplierDocuments
            .FromSqlInterpolated($@"SELECT * FROM supplier_documents WHERE ""TenantId"" = {_tenant.TenantId} AND ""Id"" = {c.DocumentId} FOR UPDATE")
            .IgnoreQueryFilters().FirstOrDefaultAsync(ct);
        if (doc is null) return Fail("Document not found.", SupplierDocumentErrors.NotFound);
        if (doc.Status == SupplierDocumentStatus.Posted) return Fail("A posted document cannot be rejected.", SupplierDocumentErrors.AlreadyPosted);
        if (doc.Status == SupplierDocumentStatus.Rejected)
            return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));
        doc.Status = SupplierDocumentStatus.Rejected;
        doc.RejectedReason = reason;
        doc.ApprovedVersion = null;
        doc.UpdatedAt = DateTime.UtcNow;
        SupplierDocumentRules.Log(_db, doc, "Rejected", _user.UserId, reason);
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));
    }
}

// ── Post an approved draft (normal direct-purchase posting, once) ───────────────────────────────

public class PostSupplierDocument_Command : IRequest<Result<SupplierDocument_Response>>
{
    public Guid DocumentId { get; set; }
}

public class PostSupplierDocument_Handler : IRequestHandler<PostSupplierDocument_Command, Result<SupplierDocument_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;
    public PostSupplierDocument_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    { _db = db; _tenant = tenant; _user = user; _audit = audit; }

    /// <summary>The direct-purchase key is fixed per document, so any repeat returns the first posting.</summary>
    public static string PostingKey(Guid documentId) => $"doc-{documentId:N}";

    /// <summary>The key the screen sends for the operations journal ("doc-post-" + document id).</summary>
    public static string JournalKey(Guid documentId) => $"doc-post-{documentId}";

    /// <summary>
    /// W3-10 (manual check finding): the operations journal shows a posting's reference from its stored
    /// result. Store a small result (document, file, status) under the screen's journal key, so Operation
    /// status shows "Supplier document … (Posted)" with a link. No business data beyond that.
    /// </summary>
    private async Task JournalResultAsync(SupplierDocument doc, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new { DocumentId = doc.Id, doc.FileName, Status = doc.Status.ToString(), doc.PostedSupplierBillId });
        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
            VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {doc.TenantId}, {JournalKey(doc.Id)}, {BoutiquePOS.Application.Common.Operations.OperationJournal.SupplierDocumentPost}, {"supplier-document-post"}, {json})
            ON CONFLICT (""TenantId"", ""OperationKey"") DO UPDATE SET ""ResponseJson"" = EXCLUDED.""ResponseJson""", ct);
    }

    public async Task<Result<SupplierDocument_Response>> Handle(PostSupplierDocument_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<SupplierDocument_Response> Fail(string m, string? code) => Result<SupplierDocument_Response>.Failure(m, code ?? SupplierDocumentErrors.Invalid);
        var watch = Stopwatch.StartNew();
        string? failure = null;
        string? failureCode = null;

        await using (var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null)
        {
            var doc = await _db.SupplierDocuments
                .FromSqlInterpolated($@"SELECT * FROM supplier_documents WHERE ""TenantId"" = {tenantId} AND ""Id"" = {c.DocumentId} FOR UPDATE")
                .IgnoreQueryFilters().FirstOrDefaultAsync(ct);
            if (doc is null) return Fail("Document not found.", SupplierDocumentErrors.NotFound);
            if (doc.Status == SupplierDocumentStatus.Posted)
            {
                await JournalResultAsync(doc, ct);
                if (tx is not null) await tx.CommitAsync(ct);
                return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));   // already done: same result
            }
            if (doc.Status == SupplierDocumentStatus.Rejected) return Fail("This document was rejected.", SupplierDocumentErrors.Rejected);
            if (doc.Status != SupplierDocumentStatus.Approved || doc.ApprovedVersion != doc.DraftVersion)
                return Fail("Only an approved, unchanged draft can be posted. Review and approve it first.", SupplierDocumentErrors.NotApproved);

            var d = SupplierDocumentRules.ReadDraft(doc.DraftJson);
            var posted = await new PostDirectPurchase_Handler(_db, _tenant, _user, _audit).Handle(new PostDirectPurchase_Command
            {
                OperationKey = PostingKey(doc.Id),
                SupplierId = d.SupplierId ?? Guid.Empty,
                BillNumber = d.BillNumber ?? string.Empty,
                BillDate = d.BillDate ?? default,
                ReceivingKind = d.ReceivingKind,
                ReceivingLocationId = d.ReceivingLocationId,
                Remarks = string.IsNullOrWhiteSpace(d.Remarks) ? $"From supplier document {doc.FileName}" : d.Remarks,
                BillDiscountAmount = d.BillDiscountAmount,
                FreightAmount = d.FreightAmount,
                OtherChargesAmount = d.OtherChargesAmount,
                RoundingAmount = d.RoundingAmount,
                Lines = d.Lines.Select(l => new DirectPurchaseLineInput
                {
                    ProductVariantId = l.ProductVariantId ?? Guid.Empty, Quantity = l.Quantity, FreeQuantity = l.FreeQuantity,
                    UnitCost = l.UnitCost, LineDiscountAmount = l.LineDiscountAmount, TaxRate = l.TaxRate, TaxAmount = l.TaxAmount,
                }).ToList(),
            }, ct);

            if (posted.IsSuccess)
            {
                doc.Status = SupplierDocumentStatus.Posted;
                doc.PostedPurchaseOrderId = posted.Data!.PurchaseOrderId;
                doc.PostedSupplierBillId = posted.Data.SupplierBillId;
                doc.PostedAt = DateTime.UtcNow;
                doc.UpdatedAt = DateTime.UtcNow;
                SupplierDocumentRules.Log(_db, doc, "Posted", _user.UserId,
                    $"Posted as {posted.Data.PurchaseNumber}, receipt {posted.Data.ReceiptNumber}, bill {posted.Data.BillNumber}.", (int)watch.ElapsedMilliseconds);
                await _db.SaveChangesAsync(ct);
                await JournalResultAsync(doc, ct);
                if (tx is not null) await tx.CommitAsync(ct);
                return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));
            }
            failure = posted.Error ?? "The purchase could not be posted.";
            failureCode = posted.Code;
        }

        // The posting was rolled back; record the failure in the processing log on its own.
        SupplierDocumentRules.ForgetChanges(_db);
        var again = await _db.SupplierDocuments.AsNoTracking().FirstAsync(d => d.TenantId == tenantId && d.Id == c.DocumentId, ct);
        SupplierDocumentRules.Log(_db, again, "PostFailed", _user.UserId, failure, (int)watch.ElapsedMilliseconds);
        await _db.SaveChangesAsync(ct);
        return Fail(failure!, failureCode);
    }
}
