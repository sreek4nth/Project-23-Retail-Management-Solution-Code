using BoutiquePOS.Domain.Entities.Settings;

namespace BoutiquePOS.Application.Features.Settings;

// W1 NR-22 / ENG-01, ENG-09: the supported settings, their types, allowed levels and platform defaults.
// Only keys listed here can be stored (no free-form configuration). Values are validated and
// normalised before saving. Secret settings are never returned or audited in clear text.
// Business rules that need a customer decision (rates, units, numbering, tax) are NOT added here
// until the decision is approved. A switch for such a rule may be added only with a default that
// keeps today's behaviour (for example catalog.brand_required = false, pending DEC-06).

public enum SettingType
{
    Boolean = 1,
    Integer = 2,
    Text = 3,
    Choice = 4,
}

public sealed record SettingDefinition(
    string Key,
    SettingType Type,
    string DefaultValue,
    IReadOnlySet<ConfigLevel> AllowedLevels,
    string Description,
    int? Min = null,
    int? Max = null,
    int? MaxLength = null,
    IReadOnlyList<string>? Options = null,
    bool IsSecret = false,
    string? Pattern = null,
    string? PatternHint = null)
{
    /// <summary>Returns the normalised value, or null with an error message when invalid.</summary>
    public (string? Value, string? Error) Normalize(string? raw)
    {
        var text = (raw ?? string.Empty).Trim();
        switch (Type)
        {
            case SettingType.Boolean:
                if (bool.TryParse(text, out var b)) return (b ? "true" : "false", null);
                return (null, "Value must be true or false.");
            case SettingType.Integer:
                if (!int.TryParse(text, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out var i))
                    return (null, "Value must be a whole number.");
                if (Min is { } min && i < min) return (null, $"Value must be at least {min}.");
                if (Max is { } max && i > max) return (null, $"Value must be at most {max}.");
                return (i.ToString(System.Globalization.CultureInfo.InvariantCulture), null);
            case SettingType.Text:
                if (MaxLength is { } len && text.Length > len) return (null, $"Value must be at most {len} characters.");
                // W4 slice 5: a text setting may have a fixed form (for example a UPI ID). Empty is always allowed.
                if (Pattern is not null && text.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(text, Pattern))
                    return (null, PatternHint ?? "Value is not in the expected form.");
                return (text, null);
            case SettingType.Choice:
                var match = Options?.FirstOrDefault(o => string.Equals(o, text, StringComparison.OrdinalIgnoreCase));
                return match is null
                    ? (null, $"Value must be one of: {string.Join(", ", Options ?? Array.Empty<string>())}.")
                    : (match, null);
            default:
                return (null, "Unsupported setting type.");
        }
    }

    public string Display(string? value) => IsSecret ? "***" : value ?? "(inherit)";
}

public interface ISettingRegistry
{
    IReadOnlyCollection<SettingDefinition> All { get; }
    SettingDefinition? Find(string key);
}

public sealed class SettingRegistry : ISettingRegistry
{
    private static readonly IReadOnlySet<ConfigLevel> AllLevels = Enum.GetValues<ConfigLevel>().ToHashSet();
    private static readonly IReadOnlySet<ConfigLevel> UpToCounter =
        new HashSet<ConfigLevel> { ConfigLevel.Group, ConfigLevel.LegalEntity, ConfigLevel.Shop, ConfigLevel.Counter };
            private static readonly IReadOnlySet<ConfigLevel> GroupOnly = new HashSet<ConfigLevel> { ConfigLevel.Group };
    private static readonly IReadOnlySet<ConfigLevel> UpToShop =
        new HashSet<ConfigLevel> { ConfigLevel.Group, ConfigLevel.LegalEntity, ConfigLevel.Shop };

    /// <summary>Default registry: neutral settings; rule switches default to today's behaviour.</summary>
    public static SettingRegistry Default { get; } = new(new[]
    {
        new SettingDefinition("ui.page_size", SettingType.Integer, "25", AllLevels,
            "Rows per page in lists.", Min: 10, Max: 200),
        new SettingDefinition("ui.theme", SettingType.Choice, "system", AllLevels,
            "Colour theme.", Options: new[] { "system", "light", "dark" }),
        new SettingDefinition("receipt.footer_text", SettingType.Text, "", UpToCounter,
            "Text printed at the bottom of receipts.", MaxLength: 200),
                    // Products belong to the whole company, so this is set once for the company.
        new SettingDefinition("catalog.brand_required", SettingType.Boolean, "false", GroupOnly,
            "Brand is required for products."),
        // W1 slice 7a: names of the five selling rate slots. Real names are customer decision DEC-03.
        RateName(1), RateName(2), RateName(3), RateName(4), RateName(5),
        // W1 slice 7c: OFF = only Owner/Manager can bill at rates 1-5; a cashier bills at the selling price.
        // The real rule is customer decision DEC-03.
        new SettingDefinition("billing.cashier_can_choose_rate", SettingType.Boolean, "false", GroupOnly,
            "Cashiers can choose selling rates on bill lines."),
        // W3 slice 3 (NR-12; DEC-04 open): purchase costing rules. Default "not_set" keeps today's
        // behaviour: free goods are refused and no landed cost is allocated. Values chosen for tests
        // or demos are synthetic, not the accountant's rules.
        new SettingDefinition("purchase.free_goods_cost", SettingType.Choice, "not_set", GroupOnly,
            "Cost of free units: spread = paid value over paid + free units; zero_cost = free units at zero (DEC-04a).",
            Options: new[] { "not_set", "spread", "zero_cost" }),
        new SettingDefinition("purchase.charges_allocation", SettingType.Choice, "not_set", GroupOnly,
            "How a bill discount, freight and other charges are shared over the lines (DEC-04b/c).",
            Options: new[] { "not_set", "by_value", "by_quantity" }),
        new SettingDefinition("purchase.gst_in_cost", SettingType.Choice, "not_set", GroupOnly,
            "GST on purchases: recoverable (left out of stock cost) or not recoverable (added to cost) (DEC-04d).",
            Options: new[] { "not_set", "recoverable", "not_recoverable" }),
        // W3 slice 5 (DOC-11): limits for supplier documents taken in for review.
        new SettingDefinition("documents.max_file_mb", SettingType.Integer, "5", GroupOnly,
            "Largest supplier document that can be taken in (MB).", Min: 1, Max: 20),
        new SettingDefinition("documents.max_pages", SettingType.Integer, "10", GroupOnly,
            "Most pages in a supplier PDF that can be taken in.", Min: 1, Max: 50),
        // W3 slice 6: switch for reading the PDF text layer on this server (PdfPig). Off = every draft is typed by hand.
        // W4-0 (W3 review, GAP-W3-001): OFF by default. PdfPig 0.1.16 has open advisories; the reviewer asked to keep
        // PDF processing off until reachability and containment are established. With it off, no PdfPig code runs
        // (page counting at intake is our own byte scan); manual entry still works.
        new SettingDefinition("documents.pdf_text_reading", SettingType.Choice, "off", GroupOnly,
            "Read the text of supplier PDFs on this server to fill drafts (a person still checks every draft).",
            Options: new[] { "on", "off" }),
        // W3 slice 7: switch for reading scans and photos with OCR (Tesseract on this server). OFF by default:
        // the Tesseract package in the current Ubuntu 24.04 base image has open advisories (see W3-7 assessment); turning
        // it on is a reviewer decision.
        new SettingDefinition("documents.ocr", SettingType.Choice, "off", GroupOnly,
            "Read scanned bills and photos with OCR on this server (a person still checks every draft; unsure words are marked).",
            Options: new[] { "on", "off" }),
        new SettingDefinition("purchase.allocation_remainder", SettingType.Choice, "not_set", GroupOnly,
            "Paise left over after sharing, and the bill rounding: added to the largest line or kept separate (DEC-04e).",
            Options: new[] { "not_set", "largest_line", "separate" }),
        // W4 slice 5 (CTL-04, CTL-06): counting the drawer note by note at shift close. "optional" keeps today's
        // behaviour (one counted total); "required" makes the cashier enter the count of each note and coin.
        new SettingDefinition("cash.denomination_count", SettingType.Choice, "optional", UpToShop,
            "Cashiers enter the number of each note and coin when they close a shift.",
            Options: new[] { "optional", "required" }),
        // W4 slice 5 (ADM-11, CTL-03): the UPI payee shown to the customer at the counter. Empty = nothing shown
        // (today's behaviour). Enter only the UPI ID the owner has approved for that shop's legal entity. Showing it
        // does not verify any payment: a UPI tender recorded on a bill is the cashier's record, checked later.
        new SettingDefinition("payments.upi_payee_vpa", SettingType.Text, "", UpToShop,
            "UPI ID shown to customers when they pay by UPI (approved by the owner; empty = not shown).",
            MaxLength: 100, Pattern: @"^[A-Za-z0-9._-]{2,256}@[A-Za-z][A-Za-z0-9]{1,63}$",
            PatternHint: "Enter a UPI ID like shopname@bank."),
        new SettingDefinition("payments.upi_payee_name", SettingType.Text, "", UpToShop,
            "Payee name shown with the UPI ID.", MaxLength: 100),
        // W5 slice 3 (W5-03; DEC-09 open): the print profile of a counter, shop, entity or the group. The defaults keep
        // today's behaviour (an 80 mm thermal receipt; a reprint needs no reason). The real print samples and printer
        // are customer decision DEC-09 and need the actual device.
        new SettingDefinition("print.default_format", SettingType.Choice, "thermal", UpToCounter,
            "What the Print button prints first: the thermal receipt or the A4 tax invoice.",
            Options: new[] { "thermal", "a4" }),
        new SettingDefinition("print.receipt_width", SettingType.Choice, "80mm", UpToCounter,
            "Paper width of the receipt printer. text-40 / text-80: plain text of 40 or 80 characters a line, for a dot-matrix printer (W5.1-2a; the default keeps today's 80 mm receipt).",
            Options: new[] { "80mm", "58mm", "text-40", "text-80" }),
        new SettingDefinition("print.reprint_reason_required", SettingType.Boolean, "false", UpToShop,
            "A reason must be typed before a copy of an invoice is printed again."),
        // W5 slice 4 (W5-04; ADM-17): the largest catalog import in one job. The default keeps today's limit (5000 rows).
        new SettingDefinition("bulk.max_import_rows", SettingType.Integer, "5000", GroupOnly,
            "Most rows in one catalog import.", Min: 100, Max: 5000),
        // W5 slice 6 (W5-07; ADM-18; DEC-10 open): the backup policy the owner has approved. "not_set" (default) means no
        // policy is claimed; the status screen then only lists the recorded evidence and never calls a backup overdue.
        new SettingDefinition("backup.frequency", SettingType.Choice, "not_set", GroupOnly,
            "How often a backup must be taken (approved policy).", Options: new[] { "not_set", "daily", "weekly" }),
        new SettingDefinition("backup.retention_days", SettingType.Integer, "0", GroupOnly,
            "How many days backups are kept (approved policy; 0 = not set).", Min: 0, Max: 3650),
    });

    private static SettingDefinition RateName(int slot) =>
        new($"catalog.rate_name_{slot}", SettingType.Text, $"Rate {slot}", GroupOnly,
            $"Name of selling rate {slot}.", MaxLength: 30);

    private readonly Dictionary<string, SettingDefinition> _byKey;

    public SettingRegistry(IEnumerable<SettingDefinition> definitions) =>
        _byKey = definitions.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public IReadOnlyCollection<SettingDefinition> All => _byKey.Values;
    public SettingDefinition? Find(string key) => _byKey.GetValueOrDefault(key);
}