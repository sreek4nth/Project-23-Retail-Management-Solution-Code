using System.Globalization;
using System.Text.RegularExpressions;
using BoutiquePOS.Application.Features.SupplierDocuments;

namespace BoutiquePOS.Application.Common.Documents;

// W3 slice 6 (NR-13; DOC-12, DOC-16, DOC-17; check W3-03): reading the text layer of a supplier's PDF bill
// with a supplier template. Only fills a draft for a person to check. Rules:
//   - Text is read locally (PdfPig, see Infrastructure); no external or paid service, nothing leaves the server.
//   - Reading is bounded: page limit, size limit, time limit and a text length limit.
//   - Template patterns run with RegexOptions.NonBacktracking and a time limit, so a bad pattern cannot hang
//     the server. Patterns that need backtracking (back-references, look-arounds) are refused when saved.
//   - A value that cannot be read is left empty and listed as uncertain; nothing is guessed.

public interface IPdfTextReader
{
    /// <summary>Reads the text layer, line by line (top to bottom), of at most maxPages pages.</summary>
    Task<PdfTextResult> ReadAsync(byte[] pdf, int maxPages, CancellationToken ct);

    /// <summary>W3 slice 7: the largest image on each page (a scan), as JPEG or PNG bytes, for OCR.</summary>
    Task<PdfImagesResult> PageImagesAsync(byte[] pdf, int maxPages, CancellationToken ct);
}

public sealed class PdfImagesResult
{
    public bool Success { get; init; }
    public List<byte[]> Images { get; init; } = new();
    public string? Error { get; init; }
    public static PdfImagesResult Failed(string error) => new() { Success = false, Error = error };
}

public sealed class PdfTextResult
{
    public bool Success { get; init; }
    public string Text { get; init; } = string.Empty;
    public int PagesRead { get; init; }
    public string? Error { get; init; }
    /// <summary>W3 slice 7: the PDF opened fine but has no text (a scan): OCR may read its images.</summary>
    public bool NoTextLayer { get; init; }
    public static PdfTextResult Failed(string error) => new() { Success = false, Error = error };
}

/// <summary>The rules of one template version (stored as JSON). Patterns are .NET regular expressions.</summary>
public class SupplierTemplateRules
{
    /// <summary>Text that must appear in the file to use this template automatically (for example the supplier's GSTIN).</summary>
    public string? MatchText { get; set; }
    public string? BillNumberPattern { get; set; }
    public string? BillDatePattern { get; set; }
    /// <summary>Date formats tried in order, for example "dd-MM-yyyy", "dd/MM/yyyy".</summary>
    public List<string> DateFormats { get; set; } = new() { "dd-MM-yyyy", "dd/MM/yyyy", "dd.MM.yyyy" };
    /// <summary>One item line. Named groups: item, qty, rate (needed); free, disc, gst, tax (optional).</summary>
    public string? LinePattern { get; set; }
    public string? BillDiscountPattern { get; set; }
    public string? FreightPattern { get; set; }
    public string? OtherChargesPattern { get; set; }
    public string? RoundingPattern { get; set; }
    /// <summary>The bill total as printed; used only to check the lines read (a difference is shown, never changed).</summary>
    public string? TotalPattern { get; set; }
}

public sealed class TemplateReadResult
{
    public SupplierDocumentDraft Draft { get; init; } = new();
    public List<string> Notes { get; init; } = new();
    public decimal? PrintedTotal { get; init; }
}

public static class DocumentReading
{
    public const int MaxPatternLength = 500;
    public const int MaxTextLength = 200_000;
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(1);
    private static readonly string[] LineGroups = { "item", "qty", "rate", "free", "disc", "gst", "tax" };

    /// <summary>Upper case, single spaces, trimmed: how supplier item text is compared with aliases.</summary>
    public static string NormaliseItemText(string? text)
    {
        var t = Regex.Replace((text ?? string.Empty).Trim().ToUpperInvariant(), @"\s+", " ");
        return t.Length <= 200 ? t : t[..200];
    }

    private static Regex Compile(string pattern) =>
        new(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Multiline, PatternTimeout);

    /// <summary>
    /// W3-10 (manual check finding): spaces before or after a pattern are a copy-paste accident that makes
    /// "^" never match. Every pattern, the match text and the date formats are trimmed before use and saving.
    /// </summary>
    public static SupplierTemplateRules Tidy(SupplierTemplateRules r)
    {
        static string? T(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return new SupplierTemplateRules
        {
            MatchText = T(r.MatchText), BillNumberPattern = T(r.BillNumberPattern), BillDatePattern = T(r.BillDatePattern),
            LinePattern = T(r.LinePattern), BillDiscountPattern = T(r.BillDiscountPattern), FreightPattern = T(r.FreightPattern),
            OtherChargesPattern = T(r.OtherChargesPattern), RoundingPattern = T(r.RoundingPattern), TotalPattern = T(r.TotalPattern),
            DateFormats = (r.DateFormats ?? new List<string>()).Select(f => f?.Trim() ?? string.Empty).Where(f => f.Length > 0).ToList(),
        };
    }

    /// <summary>Problems with the rules (empty = can be saved).</summary>
    public static List<string> Check(SupplierTemplateRules r)
    {
        var problems = new List<string>();
        void One(string name, string? pattern, bool required = false, params string[] groups)
        {
            if (string.IsNullOrWhiteSpace(pattern)) { if (required) problems.Add($"{name}: a pattern is needed."); return; }
            if (pattern.Length > MaxPatternLength) { problems.Add($"{name}: the pattern is longer than {MaxPatternLength} characters."); return; }
            try
            {
                var regex = Compile(pattern);
                var names = regex.GetGroupNames();
                foreach (var g in groups)
                    if (!names.Contains(g)) problems.Add($"{name}: the pattern needs the group (?<{g}>...).");
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException)
            {
                problems.Add($"{name}: the pattern is not valid or needs back-tracking ({e.Message.Split('\n')[0]}).");
            }
        }
        if (r.MatchText is { Length: > 200 }) problems.Add("Match text: at most 200 characters.");
        One("Bill number", r.BillNumberPattern, required: true);
        One("Bill date", r.BillDatePattern);
        One("Item line", r.LinePattern, true, "item", "qty", "rate");
        One("Bill discount", r.BillDiscountPattern);
        One("Freight", r.FreightPattern);
        One("Other charges", r.OtherChargesPattern);
        One("Rounding", r.RoundingPattern);
        One("Bill total", r.TotalPattern);
        if (r.DateFormats.Count is 0 or > 5 || r.DateFormats.Any(f => string.IsNullOrWhiteSpace(f) || f.Length > 20))
            problems.Add("Date formats: give 1 to 5 formats, for example dd-MM-yyyy.");
        return problems;
    }

    public static bool Matches(SupplierTemplateRules r, string text) =>
        !string.IsNullOrWhiteSpace(r.MatchText) && text.Contains(r.MatchText.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Plain number as printed: "1,180.00", "₹ 20", "-0.40". Null when it is not a clear number.</summary>
    public static decimal? ParseAmount(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var t = raw.Replace("₹", "").Replace("Rs.", "", StringComparison.OrdinalIgnoreCase).Replace(",", "").Replace(" ", "").Replace("%", "").Trim();
        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static string? Value(Match m)
    {
        if (!m.Success) return null;
        var g = m.Groups["v"];
        if (g.Success) return g.Value.Trim();
        return m.Groups.Count > 1 && m.Groups[1].Success ? m.Groups[1].Value.Trim() : m.Value.Trim();
    }

    /// <summary>Reads the text with the rules. Pure: no database. Supplier and item matching are added by the caller.</summary>
    public static TemplateReadResult Apply(SupplierTemplateRules r, string text, IReadOnlyCollection<string>? lowConfidenceWords = null)
    {
        // W3 slice 7: words the OCR was not sure of; a value or line that uses one is marked "to check".
        var unsure = new HashSet<string>(lowConfidenceWords ?? Array.Empty<string>(), StringComparer.Ordinal);
        bool Unsure(string? value) =>
            unsure.Count > 0 && value is not null && value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(unsure.Contains);
        var unsureLines = 0;
        var draft = new SupplierDocumentDraft();
        var notes = new List<string>();
        var uncertain = draft.UncertainFields;
        if (text.Length > MaxTextLength) text = text[..MaxTextLength];

        string? Find(string? pattern, string field)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return null;
            try
            {
                var v = Value(Compile(pattern).Match(text));
                if (v is null || Unsure(v)) uncertain.Add(field);
                return v;
            }
            catch (RegexMatchTimeoutException) { uncertain.Add(field); notes.Add($"{field}: the pattern took too long."); return null; }
        }

        decimal Amount(string? pattern, string field)
        {
            var raw = Find(pattern, field);
            if (raw is null) return 0m;
            var v = ParseAmount(raw);
            if (v is null) { uncertain.Add(field); return 0m; }
            return v.Value;
        }

        draft.BillNumber = Find(r.BillNumberPattern, "billNumber");
        if (draft.BillNumber is { Length: > 100 }) { draft.BillNumber = null; uncertain.Add("billNumber"); }

        var rawDate = Find(r.BillDatePattern, "billDate");
        if (rawDate is not null)
        {
            // W3-10: a blank or broken date format marks the date "to check"; it never stops the reading.
            var formats = (r.DateFormats ?? new List<string>()).Select(f => f?.Trim() ?? string.Empty).Where(f => f.Length > 1).ToArray();
            DateOnly date = default;
            var parsed = false;
            if (formats.Length > 0)
            {
                try { parsed = DateOnly.TryParseExact(rawDate.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date); }
                catch (FormatException) { notes.Add("billDate: a date format is not valid."); }
            }
            if (parsed) draft.BillDate = date;
            else uncertain.Add("billDate");
        }

        if (!string.IsNullOrWhiteSpace(r.LinePattern))
        {
            var linePattern = Compile(r.LinePattern);
            foreach (var line in text.Split('\n'))
            {
                if (draft.Lines.Count >= 100) { notes.Add("Only the first 100 item lines were read."); break; }
                Match m;
                try { m = linePattern.Match(line); }
                catch (RegexMatchTimeoutException) { notes.Add("An item line took too long to read and was skipped."); continue; }
                if (!m.Success) continue;
                var i = draft.Lines.Count;
                var l = new SupplierDocumentDraftLine { SupplierItemText = m.Groups["item"].Value.Trim() };
                if (Unsure(line)) { uncertain.Add($"lines[{i}]"); unsureLines++; }
                if (l.SupplierItemText.Length > 200) l.SupplierItemText = l.SupplierItemText[..200];
                decimal Part(string group, string name, bool needed)
                {
                    var g = m.Groups[group];
                    if (!g.Success || string.IsNullOrWhiteSpace(g.Value)) { if (needed) uncertain.Add($"lines[{i}].{name}"); return 0m; }
                    var v = ParseAmount(g.Value);
                    if (v is null || v < 0) { uncertain.Add($"lines[{i}].{name}"); return 0m; }
                    return v.Value;
                }
                var qty = Part("qty", "quantity", true);
                var free = Part("free", "freeQuantity", false);
                if (qty != decimal.Truncate(qty)) { uncertain.Add($"lines[{i}].quantity"); qty = 0; }
                if (free != decimal.Truncate(free)) { uncertain.Add($"lines[{i}].freeQuantity"); free = 0; }
                l.Quantity = qty > int.MaxValue ? 0 : (int)qty;
                l.FreeQuantity = free > int.MaxValue ? 0 : (int)free;
                l.UnitCost = Part("rate", "unitCost", true);
                l.LineDiscountAmount = Part("disc", "lineDiscountAmount", false);
                l.TaxRate = Part("gst", "taxRate", false);
                l.TaxAmount = Part("tax", "taxAmount", false);
                draft.Lines.Add(l);
            }
            if (draft.Lines.Count == 0) { uncertain.Add("lines"); notes.Add("No item line matched the item line pattern."); }
            if (unsureLines > 0) notes.Add($"{unsureLines} item line(s) have words the scan reader was not sure of. Check them against the file.");
        }

        draft.BillDiscountAmount = Amount(r.BillDiscountPattern, "billDiscountAmount");
        draft.FreightAmount = Amount(r.FreightPattern, "freightAmount");
        draft.OtherChargesAmount = Amount(r.OtherChargesPattern, "otherChargesAmount");
        draft.RoundingAmount = Amount(r.RoundingPattern, "roundingAmount");
        if (draft.RoundingAmount is < -1m or > 1m) { uncertain.Add("roundingAmount"); draft.RoundingAmount = 0m; }

        decimal? printed = null;
        if (!string.IsNullOrWhiteSpace(r.TotalPattern))
        {
            var raw = Find(r.TotalPattern, "total");
            printed = ParseAmount(raw);
            if (raw is not null && printed is null) uncertain.Add("total");
            if (printed is decimal p)
            {
                var read = draft.Lines.Sum(l => l.Quantity * l.UnitCost - l.LineDiscountAmount + l.TaxAmount)
                           - draft.BillDiscountAmount + draft.FreightAmount + draft.OtherChargesAmount + draft.RoundingAmount;
                if (Math.Round(read, 2) != p)
                {
                    uncertain.Add("total");
                    notes.Add($"The lines read add up to {read:0.00}, but the bill total printed is {p:0.00}. Check every line.");
                }
            }
        }
        var distinct = uncertain.Distinct().ToList();
        uncertain.Clear();
        uncertain.AddRange(distinct);
        return new TemplateReadResult { Draft = draft, Notes = notes, PrintedTotal = printed };
    }
}
