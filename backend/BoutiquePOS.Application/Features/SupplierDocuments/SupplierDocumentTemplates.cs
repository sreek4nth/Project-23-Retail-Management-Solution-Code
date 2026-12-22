using System.Diagnostics;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Documents;
using BoutiquePOS.Domain.Entities.Documents;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierDocuments;

// W3 slice 6 (NR-13; DOC-12, DOC-13, DOC-16, DOC-17; check W3-03): supplier reading templates (versioned),
// supplier item aliases, and reading a document's PDF text into a draft. Reading never approves or
// posts: the draft goes back to "Needs review" and a person checks it against the file.
public static class TemplateErrors
{
    public const string Invalid = "template_invalid";
    public const string NotFound = "template_not_found";
    public const string StaleVersion = "template_version_changed";
    public const string AliasExists = "alias_exists";
    public const string AliasNotFound = "alias_not_found";
    public const string NothingToRead = "document_has_no_text";
}

public class TemplateItem
{
    public Guid TemplateId { get; set; }
    public Guid FamilyId { get; set; }
    public int Version { get; set; }
    public bool IsCurrent { get; set; }
    public bool IsActive { get; set; }
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public SupplierTemplateRules Rules { get; set; } = new();
    public DateTime CreatedAt { get; set; }
}

public class TemplatePreview
{
    public SupplierDocumentDraft Draft { get; set; } = new();
    public List<string> Notes { get; set; } = new();
    public List<string> RuleProblems { get; set; } = new();
    public decimal? PrintedTotal { get; set; }
    public bool MatchTextFound { get; set; }
}

public class SupplierItemAliasItem
{
    public Guid AliasId { get; set; }
    public Guid SupplierId { get; set; }
    public string SupplierItemText { get; set; } = string.Empty;
    public Guid ProductVariantId { get; set; }
    public string ProductLabel { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

internal static class TemplateRules
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static SupplierTemplateRules Read(string json) =>
        DocumentReading.Tidy(JsonSerializer.Deserialize<SupplierTemplateRules>(string.IsNullOrWhiteSpace(json) ? "{}" : json, Json) ?? new SupplierTemplateRules());

    public static string Write(SupplierTemplateRules rules) => JsonSerializer.Serialize(rules, Json);

    public static async Task<List<TemplateItem>> ItemsAsync(IAppDbContext db, IQueryable<SupplierDocumentTemplate> query, CancellationToken ct)
    {
        var rows = await query.Join(db.Suppliers, t => t.SupplierId, s => s.Id, (t, s) => new { t, SupplierName = s.Name })
            .OrderBy(x => x.SupplierName).ThenBy(x => x.t.Name).ThenByDescending(x => x.t.Version)
            .ToListAsync(ct);
        return rows.Select(x => new TemplateItem
        {
            TemplateId = x.t.Id, FamilyId = x.t.FamilyId, Version = x.t.Version, IsCurrent = x.t.IsCurrent, IsActive = x.t.IsActive,
            SupplierId = x.t.SupplierId, SupplierName = x.SupplierName, Name = x.t.Name, Rules = Read(x.t.RulesJson), CreatedAt = x.t.CreatedAt,
        }).ToList();
    }

    /// <summary>Our item for each read line, from this supplier's aliases only (never guessed).</summary>
    public static async Task MapItemsAsync(IAppDbContext db, Guid tenantId, Guid supplierId, SupplierDocumentDraft draft, CancellationToken ct)
    {
        var texts = draft.Lines.Select(l => DocumentReading.NormaliseItemText(l.SupplierItemText)).Where(t => t.Length > 0).Distinct().ToList();
        if (texts.Count == 0) return;
        var aliases = await db.SupplierItemAliases.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.SupplierId == supplierId && texts.Contains(a.SupplierItemText))
            .Join(db.ProductVariants, a => a.ProductVariantId, v => v.Id, (a, v) => new { a.SupplierItemText, v.Id, v.Sku, v.IsActive, ProductName = v.Product.Name })
            .ToListAsync(ct);
        foreach (var line in draft.Lines)
        {
            var hit = aliases.FirstOrDefault(a => a.SupplierItemText == DocumentReading.NormaliseItemText(line.SupplierItemText) && a.IsActive);
            if (hit is null) continue;
            line.ProductVariantId = hit.Id;
            line.ProductLabel = $"{hit.ProductName} — {hit.Sku}";
        }
    }

    public static async Task<string> VariantLabelAsync(IAppDbContext db, Guid tenantId, Guid variantId, CancellationToken ct) =>
        await db.ProductVariants.AsNoTracking().Where(v => v.TenantId == tenantId && v.Id == variantId)
            .Select(v => v.Product.Name + " — " + v.Sku).FirstOrDefaultAsync(ct) ?? string.Empty;
}

// ── Templates ──────────────────────────────────────────────────────────────────────────────────

public class ListTemplates_Query : IRequest<Result<List<TemplateItem>>>
{
    public Guid? SupplierId { get; set; }
    public Guid? FamilyId { get; set; }    // all versions of one template
}

public class ListTemplates_Handler : IRequestHandler<ListTemplates_Query, Result<List<TemplateItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public ListTemplates_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<List<TemplateItem>>> Handle(ListTemplates_Query q, CancellationToken ct)
    {
        var query = _db.SupplierDocumentTemplates.AsNoTracking().Where(t => t.TenantId == _tenant.TenantId);
        query = q.FamilyId is Guid family ? query.Where(t => t.FamilyId == family) : query.Where(t => t.IsCurrent);
        if (q.SupplierId is Guid supplier) query = query.Where(t => t.SupplierId == supplier);
        return Result<List<TemplateItem>>.Success(await TemplateRules.ItemsAsync(_db, query, ct));
    }
}

public class SaveTemplate_Command : IRequest<Result<TemplateItem>>
{
    public Guid? FamilyId { get; set; }          // empty = a new template
    public int? ExpectedVersion { get; set; }    // the version the person was editing
    public Guid SupplierId { get; set; }
    public string Name { get; set; } = string.Empty;
    public SupplierTemplateRules Rules { get; set; } = new();
}

public class SaveTemplate_Handler : IRequestHandler<SaveTemplate_Command, Result<TemplateItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    public SaveTemplate_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<TemplateItem>> Handle(SaveTemplate_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<TemplateItem> Fail(string m, string code) => Result<TemplateItem>.Failure(m, code);
        var name = c.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > 100) return Fail("Give the template a name (up to 100 characters).", TemplateErrors.Invalid);
        c.Rules = DocumentReading.Tidy(c.Rules);   // W3-10: no leading/trailing spaces in patterns
        var problems = DocumentReading.Check(c.Rules);
        if (problems.Count > 0) return Fail(string.Join(" ", problems), TemplateErrors.Invalid);
        if (!await _db.Suppliers.AsNoTracking().AnyAsync(s => s.TenantId == tenantId && s.Id == c.SupplierId, ct))
            return Fail("Supplier not found.", TemplateErrors.Invalid);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var template = new SupplierDocumentTemplate
        {
            TenantId = tenantId, SupplierId = c.SupplierId, Name = name, RulesJson = TemplateRules.Write(c.Rules),
            CreatedByUserId = _user.UserId, IsCurrent = true, IsActive = true, Version = 1, FamilyId = Guid.NewGuid(),
        };
        if (c.FamilyId is Guid familyId)
        {
            var current = await _db.SupplierDocumentTemplates
                .FromSqlInterpolated($@"SELECT * FROM supplier_document_templates WHERE ""TenantId"" = {tenantId} AND ""FamilyId"" = {familyId} AND ""IsCurrent"" FOR UPDATE")
                .IgnoreQueryFilters().FirstOrDefaultAsync(ct);
            if (current is null) return Fail("Template not found.", TemplateErrors.NotFound);
            if (c.ExpectedVersion != current.Version)
                return Fail($"Someone saved version {current.Version} meanwhile. Reload the template first.", TemplateErrors.StaleVersion);
            if (current.SupplierId != c.SupplierId) return Fail("A template stays with its supplier. Make a new template instead.", TemplateErrors.Invalid);
            current.IsCurrent = false;
            current.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);   // the old version stops being current before the new one is added (unique index)
            template.FamilyId = familyId;
            template.Version = current.Version + 1;
            template.IsActive = current.IsActive;
        }
        _db.SupplierDocumentTemplates.Add(template);
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        var item = (await TemplateRules.ItemsAsync(_db, _db.SupplierDocumentTemplates.AsNoTracking().Where(t => t.Id == template.Id), ct)).Single();
        return Result<TemplateItem>.Success(item);
    }
}

public class SetTemplateActive_Command : IRequest<Result<TemplateItem>>
{
    public Guid FamilyId { get; set; }
    public bool IsActive { get; set; }
}

public class SetTemplateActive_Handler : IRequestHandler<SetTemplateActive_Command, Result<TemplateItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public SetTemplateActive_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<TemplateItem>> Handle(SetTemplateActive_Command c, CancellationToken ct)
    {
        var current = await _db.SupplierDocumentTemplates.FirstOrDefaultAsync(t => t.TenantId == _tenant.TenantId && t.FamilyId == c.FamilyId && t.IsCurrent, ct);
        if (current is null) return Result<TemplateItem>.Failure("Template not found.", TemplateErrors.NotFound);
        current.IsActive = c.IsActive;
        current.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result<TemplateItem>.Success((await TemplateRules.ItemsAsync(_db, _db.SupplierDocumentTemplates.AsNoTracking().Where(t => t.Id == current.Id), ct)).Single());
    }
}

/// <summary>Tries rules on a document's text without saving anything.</summary>
public class TryTemplate_Query : IRequest<Result<TemplatePreview>>
{
    public Guid SupplierId { get; set; }
    public Guid DocumentId { get; set; }
    public SupplierTemplateRules Rules { get; set; } = new();
}

public class TryTemplate_Handler : IRequestHandler<TryTemplate_Query, Result<TemplatePreview>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public TryTemplate_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<TemplatePreview>> Handle(TryTemplate_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var doc = await _db.SupplierDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.TenantId == tenantId && d.Id == q.DocumentId, ct);
        var text = doc?.ExtractedText;
        if (doc is null || string.IsNullOrWhiteSpace(text))
            return Result<TemplatePreview>.Failure("This document has no text read from it (it may be a scan, or PDF text reading is switched off in Settings).", TemplateErrors.NothingToRead);
        q.Rules = DocumentReading.Tidy(q.Rules);   // W3-10
        var preview = new TemplatePreview { RuleProblems = DocumentReading.Check(q.Rules), MatchTextFound = DocumentReading.Matches(q.Rules, text) };
        if (preview.RuleProblems.Count > 0) return Result<TemplatePreview>.Success(preview);
        var read = DocumentReading.Apply(q.Rules, text, DocumentReader.UnsureWords(doc));
        read.Draft.SupplierId = q.SupplierId;
        await TemplateRules.MapItemsAsync(_db, tenantId, q.SupplierId, read.Draft, ct);
        preview.Draft = read.Draft;
        preview.Notes = read.Notes;
        preview.PrintedTotal = read.PrintedTotal;
        return Result<TemplatePreview>.Success(preview);
    }
}

// ── Reading a document with a template ─────────────────────────────────────────────────────────

internal static class DocumentReader
{
    /// <summary>
    /// Gets the document's text once and keeps it on the document: the PDF text layer (PdfPig), or, for a
    /// scan or photo, OCR (Tesseract, W3 slice 7). Every step is logged. Null = type the draft by hand.
    /// </summary>
    public static async Task<string?> EnsureTextAsync(IAppDbContext db, IPdfTextReader reader, IOcrEngine ocr, SupplierDocument doc, Guid userId, CancellationToken ct, byte[]? content = null)
    {
        if (!string.IsNullOrWhiteSpace(doc.ExtractedText)) return doc.ExtractedText;
        var bytes = content ?? await db.SupplierDocumentFiles.AsNoTracking().Where(f => f.TenantId == doc.TenantId && f.SupplierDocumentId == doc.Id)
            .Select(f => f.Content).FirstOrDefaultAsync(ct);
        if (bytes is null) return null;
        var maxPages = await SupplierDocumentRules.SettingAsync(db, doc.TenantId, "documents.max_pages", ct);
        var images = new List<byte[]>();

        if (doc.ContentType == "application/pdf")
        {
            if (await SupplierDocumentRules.SettingTextAsync(db, doc.TenantId, "documents.pdf_text_reading", ct) == "off")
            {
                SupplierDocumentRules.Log(db, doc, "TextNotRead", userId, "Reading PDF text is switched off in Settings (documents.pdf_text_reading).");
                return null;
            }
            var watch = Stopwatch.StartNew();
            var read = await reader.ReadAsync(bytes, maxPages, ct);
            if (read.Success)
            {
                doc.ExtractedText = read.Text;
                doc.TextSource = "PdfText";
                SupplierDocumentRules.Log(db, doc, "TextRead", userId, $"{read.PagesRead} page(s), {read.Text.Length} characters (PdfPig, on this server)", (int)watch.ElapsedMilliseconds);
                return read.Text;
            }
            SupplierDocumentRules.Log(db, doc, "TextNotRead", userId, read.Error, (int)watch.ElapsedMilliseconds);
            if (!read.NoTextLayer || !await OcrOnAsync(db, ocr, doc, ct)) return null;
            var pageImages = await reader.PageImagesAsync(bytes, maxPages, ct);
            if (!pageImages.Success)
            {
                SupplierDocumentRules.Log(db, doc, "OcrNotRun", userId, pageImages.Error);
                return null;
            }
            images.AddRange(pageImages.Images);
        }
        else
        {
            if (!await OcrOnAsync(db, ocr, doc, ct)) return null;
            images.Add(bytes);
        }

        var ocrWatch = Stopwatch.StartNew();
        var texts = new List<string>();
        var unsure = new List<string>();
        foreach (var image in images)
        {
            var result = await ocr.ReadAsync(image, ct);
            if (!result.Success)
            {
                SupplierDocumentRules.Log(db, doc, "OcrNotRun", userId, $"Page {texts.Count + 1}: {result.Error}", (int)ocrWatch.ElapsedMilliseconds);
                return null;
            }
            texts.Add(result.Text);
            unsure.AddRange(result.LowConfidenceWords);
        }
        var text = string.Join('\n', texts);
        if (text.Length > DocumentReading.MaxTextLength) text = text[..DocumentReading.MaxTextLength];
        unsure = unsure.Distinct().Take(500).ToList();
        doc.ExtractedText = text;
        doc.TextSource = "Ocr";
        doc.LowConfidenceWords = JsonSerializer.Serialize(unsure);
        SupplierDocumentRules.Log(db, doc, "OcrRead", userId,
            $"{images.Count} image(s), {text.Length} characters, {unsure.Count} word(s) not sure (Tesseract, on this server)", (int)ocrWatch.ElapsedMilliseconds);
        return text;
    }

    /// <summary>OCR is used only when switched on in Settings (default off) and Tesseract is installed. Otherwise nothing is logged here.</summary>
    private static async Task<bool> OcrOnAsync(IAppDbContext db, IOcrEngine ocr, SupplierDocument doc, CancellationToken ct) =>
        await SupplierDocumentRules.SettingTextAsync(db, doc.TenantId, "documents.ocr", ct) == "on" && await ocr.IsAvailableAsync(ct);

    /// <summary>The words the OCR was not sure of for this document (empty for PDF text).</summary>
    public static List<string> UnsureWords(SupplierDocument doc) =>
        string.IsNullOrWhiteSpace(doc.LowConfidenceWords) ? new List<string>() : JsonSerializer.Deserialize<List<string>>(doc.LowConfidenceWords) ?? new List<string>();

    /// <summary>Fills a new draft version from the template. The approval (if any) is cleared.</summary>
    public static async Task ApplyAsync(IAppDbContext db, SupplierDocument doc, SupplierDocumentTemplate template, string text, Guid userId, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var rules = TemplateRules.Read(template.RulesJson);
        var read = DocumentReading.Apply(rules, text, UnsureWords(doc));
        var old = SupplierDocumentRules.ReadDraft(doc.DraftJson);
        read.Draft.SupplierId = template.SupplierId;
        read.Draft.PrintedTotal = read.PrintedTotal;                // W3 slice 8: checked against the server total
        read.Draft.ReceivingKind = old.ReceivingKind;              // the place is chosen by a person, not read
        read.Draft.ReceivingLocationId = old.ReceivingLocationId;
        read.Draft.Remarks = old.Remarks;
        await TemplateRules.MapItemsAsync(db, doc.TenantId, template.SupplierId, read.Draft, ct);
        var wasApproved = doc.Status == SupplierDocumentStatus.Approved;
        doc.DraftJson = SupplierDocumentRules.WriteDraft(read.Draft);
        doc.DraftVersion += 1;
        doc.Status = SupplierDocumentStatus.ReviewRequired;
        doc.ApprovedVersion = null;
        doc.ApprovedByUserId = null;
        doc.ApprovedAt = null;
        doc.ExtractionMethod = doc.TextSource == "Ocr" ? "OCR+Template" : "Template";
        doc.TemplateId = template.Id;
        doc.TemplateVersion = template.Version;
        doc.UpdatedAt = DateTime.UtcNow;
        var mapped = read.Draft.Lines.Count(l => l.ProductVariantId.HasValue);
        SupplierDocumentRules.Log(db, doc, "TemplateRead", userId,
            $"Template '{template.Name}' version {template.Version}: {read.Draft.Lines.Count} line(s), {mapped} matched to our items, {read.Draft.UncertainFields.Count} value(s) to check.",
            (int)watch.ElapsedMilliseconds);
        foreach (var note in read.Notes.Take(5)) SupplierDocumentRules.Log(db, doc, "ReadNote", userId, note);
        if (wasApproved) SupplierDocumentRules.Log(db, doc, "ApprovalCleared", userId, "The draft was read again; it must be approved again.");
    }

    /// <summary>The one active template whose match text is in the file, or null (none, or more than one).</summary>
    public static async Task<SupplierDocumentTemplate?> FindTemplateAsync(IAppDbContext db, Guid tenantId, string text, CancellationToken ct)
    {
        var candidates = await db.SupplierDocumentTemplates.AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.IsCurrent && t.IsActive).ToListAsync(ct);
        var hits = candidates.Where(t => DocumentReading.Matches(TemplateRules.Read(t.RulesJson), text)).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }
}

public class ReadSupplierDocument_Command : IRequest<Result<SupplierDocument_Response>>
{
    public Guid DocumentId { get; set; }
    public Guid? TemplateId { get; set; }   // empty = the template whose match text is in the file
}

public class ReadSupplierDocument_Handler : IRequestHandler<ReadSupplierDocument_Command, Result<SupplierDocument_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IPdfTextReader _reader;
    private readonly IOcrEngine _ocr;
    public ReadSupplierDocument_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IPdfTextReader reader, IOcrEngine ocr)
    { _db = db; _tenant = tenant; _user = user; _reader = reader; _ocr = ocr; }

    public async Task<Result<SupplierDocument_Response>> Handle(ReadSupplierDocument_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<SupplierDocument_Response> Fail(string m, string code) => Result<SupplierDocument_Response>.Failure(m, code);
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var doc = await _db.SupplierDocuments
            .FromSqlInterpolated($@"SELECT * FROM supplier_documents WHERE ""TenantId"" = {tenantId} AND ""Id"" = {c.DocumentId} FOR UPDATE")
            .IgnoreQueryFilters().FirstOrDefaultAsync(ct);
        if (doc is null) return Fail("Document not found.", SupplierDocumentErrors.NotFound);
        if (doc.Status == SupplierDocumentStatus.Posted) return Fail("This document is already posted.", SupplierDocumentErrors.AlreadyPosted);
        if (doc.Status == SupplierDocumentStatus.Rejected) return Fail("This document was rejected.", SupplierDocumentErrors.Rejected);

        var text = await DocumentReader.EnsureTextAsync(_db, _reader, _ocr, doc, _user.UserId, ct);
        if (text is null)
        {
            await _db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return Fail("No text could be read from this file (see the processing log). Type the draft by hand.", TemplateErrors.NothingToRead);
        }
        SupplierDocumentTemplate? template;
        if (c.TemplateId is Guid templateId)
            template = await _db.SupplierDocumentTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.TenantId == tenantId && t.Id == templateId, ct);
        else
            template = await DocumentReader.FindTemplateAsync(_db, tenantId, text, ct);
        if (template is null)
        {
            SupplierDocumentRules.Log(_db, doc, "NoTemplate", _user.UserId, "No single active template matches this file. Choose a template or type the draft by hand.");
            await _db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return Fail("No single template matches this file. Choose one, or type the draft by hand.", TemplateErrors.NotFound);
        }
        await DocumentReader.ApplyAsync(_db, doc, template, text, _user.UserId, ct);
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<SupplierDocument_Response>.Success(await SupplierDocumentRules.ToResponseAsync(_db, doc, true, ct));
    }
}

// ── Supplier item aliases ──────────────────────────────────────────────────────────────────────

public class ListItemAliases_Query : IRequest<Result<List<SupplierItemAliasItem>>>
{
    public Guid SupplierId { get; set; }
}

public class ListItemAliases_Handler : IRequestHandler<ListItemAliases_Query, Result<List<SupplierItemAliasItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public ListItemAliases_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<List<SupplierItemAliasItem>>> Handle(ListItemAliases_Query q, CancellationToken ct)
    {
        var rows = await _db.SupplierItemAliases.AsNoTracking()
            .Where(a => a.TenantId == _tenant.TenantId && a.SupplierId == q.SupplierId)
            .Join(_db.ProductVariants, a => a.ProductVariantId, v => v.Id, (a, v) => new SupplierItemAliasItem
            {
                AliasId = a.Id, SupplierId = a.SupplierId, SupplierItemText = a.SupplierItemText, ProductVariantId = a.ProductVariantId,
                ProductLabel = v.Product.Name + " — " + v.Sku, Source = a.Source, CreatedAt = a.CreatedAt,
            })
            .Take(1000).ToListAsync(ct);
        return Result<List<SupplierItemAliasItem>>.Success(rows.OrderBy(a => a.SupplierItemText, StringComparer.Ordinal).ToList());
    }
}

public class AddItemAlias_Command : IRequest<Result<SupplierItemAliasItem>>
{
    public Guid SupplierId { get; set; }
    public string SupplierItemText { get; set; } = string.Empty;
    public Guid ProductVariantId { get; set; }
}

public class AddItemAlias_Handler : IRequestHandler<AddItemAlias_Command, Result<SupplierItemAliasItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    public AddItemAlias_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<SupplierItemAliasItem>> Handle(AddItemAlias_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<SupplierItemAliasItem> Fail(string m, string code) => Result<SupplierItemAliasItem>.Failure(m, code);
        var text = DocumentReading.NormaliseItemText(c.SupplierItemText);
        if (text.Length == 0) return Fail("Type the item text as printed on the supplier's bill.", TemplateErrors.Invalid);
        if (!await _db.Suppliers.AsNoTracking().AnyAsync(s => s.TenantId == tenantId && s.Id == c.SupplierId, ct))
            return Fail("Supplier not found.", TemplateErrors.Invalid);
        var label = await TemplateRules.VariantLabelAsync(_db, tenantId, c.ProductVariantId, ct);
        if (label.Length == 0) return Fail("Item not found.", TemplateErrors.Invalid);
        var existing = await _db.SupplierItemAliases.AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.SupplierId == c.SupplierId && a.SupplierItemText == text, ct);
        if (existing is not null)
            return Fail($"'{text}' is already matched to {await TemplateRules.VariantLabelAsync(_db, tenantId, existing.ProductVariantId, ct)}. Remove that first.", TemplateErrors.AliasExists);
        var alias = new SupplierItemAlias { TenantId = tenantId, SupplierId = c.SupplierId, SupplierItemText = text, ProductVariantId = c.ProductVariantId, Source = "Manual", CreatedByUserId = _user.UserId };
        _db.SupplierItemAliases.Add(alias);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return Fail($"'{text}' was matched by someone else just now. Reload.", TemplateErrors.AliasExists); }
        return Result<SupplierItemAliasItem>.Success(new SupplierItemAliasItem
        {
            AliasId = alias.Id, SupplierId = alias.SupplierId, SupplierItemText = text, ProductVariantId = alias.ProductVariantId,
            ProductLabel = label, Source = alias.Source, CreatedAt = alias.CreatedAt,
        });
    }
}

public class RemoveItemAlias_Command : IRequest<Result<bool>>
{
    public Guid AliasId { get; set; }
}

public class RemoveItemAlias_Handler : IRequestHandler<RemoveItemAlias_Command, Result<bool>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public RemoveItemAlias_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<bool>> Handle(RemoveItemAlias_Command c, CancellationToken ct)
    {
        var alias = await _db.SupplierItemAliases.FirstOrDefaultAsync(a => a.TenantId == _tenant.TenantId && a.Id == c.AliasId, ct);
        if (alias is null) return Result<bool>.Failure("Not found.", TemplateErrors.AliasNotFound);
        _db.SupplierItemAliases.Remove(alias);
        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }
}
