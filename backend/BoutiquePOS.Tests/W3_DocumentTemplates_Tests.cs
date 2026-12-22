using BoutiquePOS.Application.Common.Documents;
using BoutiquePOS.Application.Features.SupplierDocuments;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Documents;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace BoutiquePOS.Tests;

// W3 slice 6 (NR-13; DOC-12, DOC-13, DOC-16, DOC-17; check W3-03): reading a supplier's PDF bill with a
// versioned template and the supplier's item aliases. Reading only fills a draft ("Needs review"); it
// never approves or posts. SYNTHETIC SAMPLES ONLY (DEC-05): the PDFs are made in the test with PdfPig's
// writer; the supplier, GSTIN-like text, items and amounts are invented.
public class W3_DocumentTemplates_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid SupplierId, Guid EmulsionId, Guid PuttyId);

    private const string Gstin = "29AAAAA0000A1Z5";   // synthetic

    private static byte[] Pdf(params string[] lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        double y = 800;
        foreach (var line in lines)
        {
            page.AddText(line, 10, new PdfPoint(40, y), font);
            y -= 16;
        }
        return builder.Build();
    }

    private static byte[] SyntheticBill(string billNumber, string total = "1436.00") => Pdf(
        "SYNTHETIC PAINT DISTRIBUTORS GSTIN " + Gstin,
        $"Invoice No: {billNumber} Date: 20-12-2026",
        "EMULSION WHITE 4LTR 10 100.00 18 180.00",
        "PUTTY 1KG 5 40.00 18 36.00",
        "Freight 20.00",
        "Total " + total);

    private static SupplierTemplateRules Rules(string? freight = @"Freight\s+(?<v>[\d,.]+)") => new()
    {
        MatchText = Gstin,
        BillNumberPattern = @"Invoice No:\s*(?<v>\S+)",
        BillDatePattern = @"Date:\s*(?<v>\d{2}-\d{2}-\d{4})",
        LinePattern = @"^(?<item>[A-Z][A-Z0-9 ]*?)\s+(?<qty>\d+)\s+(?<rate>[\d,]+\.\d{2})\s+(?<gst>\d+)\s+(?<tax>[\d,]+\.\d{2})$",
        FreightPattern = freight,
        TotalPattern = @"Total\s+(?<v>[\d,.]+)",
    };

    // ── No database ──────────────────────────────────────────────────────────────────────────

    // W3-10 (manual check, 22 Dec 2026): an item-line pattern pasted with spaces before "^" read no lines.
    [Fact]
    public async Task Spaces_around_patterns_are_removed_before_reading()
    {
        var read = await new PdfPigTextReader().ReadAsync(SyntheticBill("SPD/3001"), 10, default);
        var good = Rules();
        var pasted = Rules();
        pasted.LinePattern = "        " + good.LinePattern + "  ";
        pasted.BillNumberPattern = "  " + good.BillNumberPattern;
        pasted.MatchText = " " + Gstin + " ";
        pasted.DateFormats = new List<string> { " dd-MM-yyyy ", " " };
        var asPasted = DocumentReading.Apply(pasted, read.Text);   // the finding, as pasted: no lines, and no crash
        Assert.Empty(asPasted.Draft.Lines);
        Assert.Equal(new DateOnly(2026, 12, 20), asPasted.Draft.BillDate);   // a blank date format is skipped

        var tidy = DocumentReading.Tidy(pasted);
        Assert.Equal((good.LinePattern, Gstin), (tidy.LinePattern, tidy.MatchText));
        Assert.Equal(new[] { "dd-MM-yyyy" }, tidy.DateFormats.ToArray());
        var lines = DocumentReading.Apply(tidy, read.Text).Draft.Lines;
        Assert.Equal(new[] { "EMULSION WHITE 4LTR", "PUTTY 1KG" }, lines.Select(l => l.SupplierItemText).ToArray());
    }

    [Fact]
    public async Task The_reader_gives_the_text_lines_top_to_bottom()
    {
        var read = await new PdfPigTextReader().ReadAsync(SyntheticBill("SPD/601"), 10, default);
        Assert.True(read.Success, read.Error);
        var lines = read.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Invoice No: SPD/601 Date: 20-12-2026", lines[1]);
        Assert.Equal("Total 1436.00", lines[^1]);
        Assert.Equal(1, read.PagesRead);
    }

    [Fact]
    public async Task Broken_files_and_pages_without_text_are_reported_not_thrown()
    {
        var broken = await new PdfPigTextReader().ReadAsync("%PDF-1.4 not really a pdf"u8.ToArray(), 10, default);
        Assert.False(broken.Success);
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4);   // like a scan: no text layer
        var empty = await new PdfPigTextReader().ReadAsync(builder.Build(), 10, default);
        Assert.False(empty.Success);
        Assert.Contains("no text layer", empty.Error);
    }

    [Fact]
    public async Task A_template_reads_the_values_and_checks_the_printed_total()
    {
        var text = (await new PdfPigTextReader().ReadAsync(SyntheticBill("SPD/601"), 10, default)).Text;
        var read = DocumentReading.Apply(Rules(), text);
        var d = read.Draft;
        Assert.Equal(("SPD/601", new DateOnly(2026, 12, 20)), (d.BillNumber, d.BillDate!.Value));
        Assert.Equal(2, d.Lines.Count);
        Assert.Equal(("EMULSION WHITE 4LTR", 10, 100.00m, 18m, 180.00m), (d.Lines[0].SupplierItemText, d.Lines[0].Quantity, d.Lines[0].UnitCost, d.Lines[0].TaxRate, d.Lines[0].TaxAmount));
        Assert.Equal(("PUTTY 1KG", 5, 40.00m), (d.Lines[1].SupplierItemText, d.Lines[1].Quantity, d.Lines[1].UnitCost));
        Assert.Equal(20.00m, d.FreightAmount);
        Assert.Equal(1436.00m, read.PrintedTotal);
        Assert.Empty(d.UncertainFields);

        // A printed total that does not agree is shown as a value to check; nothing is changed to fit.
        var wrong = DocumentReading.Apply(Rules(), (await new PdfPigTextReader().ReadAsync(SyntheticBill("SPD/602", "1500.00"), 10, default)).Text);
        Assert.Contains("total", wrong.Draft.UncertainFields);
        Assert.Contains(wrong.Notes, n => n.Contains("1436.00") && n.Contains("1500.00"));
        Assert.Equal(20.00m, wrong.Draft.FreightAmount);
    }

    [Fact]
    public void Rules_are_checked_before_saving()
    {
        Assert.Empty(DocumentReading.Check(Rules()));
        var backReference = Rules();
        backReference.BillNumberPattern = @"(?<v>\w)\k<v>";
        Assert.Contains(DocumentReading.Check(backReference), p => p.StartsWith("Bill number"));
        var noGroups = Rules();
        noGroups.LinePattern = @"(?<item>\w+)\s+(?<qty>\d+)";
        Assert.Contains(DocumentReading.Check(noGroups), p => p.Contains("(?<rate>"));
        var tooLong = Rules();
        tooLong.TotalPattern = new string('a', DocumentReading.MaxPatternLength + 1);
        Assert.Contains(DocumentReading.Check(tooLong), p => p.StartsWith("Bill total"));
        Assert.Equal(1180.5m, DocumentReading.ParseAmount("Rs. 1,180.50"));
        Assert.Null(DocumentReading.ParseAmount("1O0.00"));
    }

    // ── With the database ────────────────────────────────────────────────────────────────────

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W3-6", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        var category = new Category { TenantId = tid, Name = "Paints" };
        var emulsion = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 4L", ProductCode = "SEMU", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var putty = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic putty 1kg", ProductCode = "SPUT", HsnCode = "3214", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var emulsionVariant = new ProductVariant { TenantId = tid, ProductId = emulsion.Id, Sku = "SEMU-4L", CostPrice = 100m, SellingPrice = 160m, IsActive = true };
        var puttyVariant = new ProductVariant { TenantId = tid, ProductId = putty.Id, Sku = "SPUT-1K", CostPrice = 40m, SellingPrice = 60m, IsActive = true };
        db.Suppliers.Add(supplier);
        // W4-0: PDF text reading is OFF by default (GAP-W3-001); these tests switch it on to exercise the reader.
        db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "documents.pdf_text_reading", Level = ConfigLevel.Group, ScopeId = Guid.Empty, Value = "on", Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
        db.Categories.Add(category);
        db.Products.AddRange(emulsion, putty);
        db.ProductVariants.AddRange(emulsionVariant, puttyVariant);
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, supplier.Id, emulsionVariant.Id, puttyVariant.Id);
    }

    private static async Task<TemplateItem> SaveAsync(BoutiqueDbContext db, Seeded s, SupplierTemplateRules rules, Guid? family = null, int? expected = null)
    {
        var r = await new SaveTemplate_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveTemplate_Command { FamilyId = family, ExpectedVersion = expected, SupplierId = s.SupplierId, Name = "Synthetic distributor bill", Rules = rules }, default);
        Assert.True(r.IsSuccess, r.Error);
        db.ChangeTracker.Clear();
        return r.Data!;
    }

    private static async Task<SupplierDocument_Response> TakeInAsync(BoutiqueDbContext db, Seeded s, byte[] file)
    {
        var r = await new TakeInSupplierDocument_Handler(db, s.Tenant, s.Owner, new PdfPigTextReader(), new NoOcr())
            .Handle(new TakeInSupplierDocument_Command { FileName = "synthetic-bill.pdf", Content = file }, default);
        Assert.True(r.IsSuccess, r.Error);
        db.ChangeTracker.Clear();
        return r.Data!;
    }

    [PostgreSqlC1Fact]
    public async Task A_matching_template_fills_the_draft_and_known_items_are_matched()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-tpl-read");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        await SaveAsync(db, s, Rules());
        var alias = await new AddItemAlias_Handler(db, s.Tenant, s.Owner)
            .Handle(new AddItemAlias_Command { SupplierId = s.SupplierId, SupplierItemText = "  emulsion   white 4ltr ", ProductVariantId = s.EmulsionId }, default);
        Assert.Equal("EMULSION WHITE 4LTR", alias.Data!.SupplierItemText);
        db.ChangeTracker.Clear();

        var doc = await TakeInAsync(db, s, SyntheticBill("SPD/601"));
        Assert.Equal(("ReviewRequired", "Template", 1, 2), (doc.Status, doc.ExtractionMethod, doc.TemplateVersion!.Value, doc.DraftVersion));
        Assert.Equal(new[] { "Received", "TextRead", "TemplateRead" }, doc.Events.Select(e => e.Event).ToArray());
        Assert.Equal((s.SupplierId, "SPD/601"), (doc.Draft.SupplierId!.Value, doc.Draft.BillNumber));
        Assert.Equal(s.EmulsionId, doc.Draft.Lines[0].ProductVariantId);
        Assert.Equal("Synthetic emulsion 4L — SEMU-4L", doc.Draft.Lines[0].ProductLabel);
        Assert.Null(doc.Draft.Lines[1].ProductVariantId);                       // no alias: left for a person
        Assert.Contains(doc.Problems, p => p.Contains("PUTTY 1KG") && p.Contains("choose our item"));
        Assert.Contains("Invoice No: SPD/601", doc.ExtractedText);
        // Reading creates no stock and no money.
        Assert.Equal(0, await db.InventoryLedger.AsNoTracking().CountAsync());
        Assert.Equal(0, await db.SupplierLedgers.AsNoTracking().CountAsync());

        // A second alias for the same text is refused (never silently replaced).
        var again = await new AddItemAlias_Handler(db, s.Tenant, s.Owner)
            .Handle(new AddItemAlias_Command { SupplierId = s.SupplierId, SupplierItemText = "EMULSION WHITE 4LTR", ProductVariantId = s.PuttyId }, default);
        Assert.Equal(TemplateErrors.AliasExists, again.Code);
    }

    [PostgreSqlC1Fact]
    public async Task Saving_makes_a_new_version_and_approval_remembers_the_items_a_person_matched()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-tpl-ver");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var v1 = await SaveAsync(db, s, Rules(freight: null));
        var doc = await TakeInAsync(db, s, SyntheticBill("SPD/701"));
        Assert.Equal((1, 0m), (doc.TemplateVersion!.Value, doc.Draft.FreightAmount));
        Assert.Contains("total", doc.Draft.UncertainFields);   // freight not read in v1, so the total does not agree

        var v2 = await SaveAsync(db, s, Rules(), v1.FamilyId, expected: 1);
        Assert.Equal((v1.FamilyId, 2), (v2.FamilyId, v2.Version));
        var stale = await new SaveTemplate_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveTemplate_Command { FamilyId = v1.FamilyId, ExpectedVersion = 1, SupplierId = s.SupplierId, Name = "x", Rules = Rules() }, default);
        Assert.Equal(TemplateErrors.StaleVersion, stale.Code);
        db.ChangeTracker.Clear();
        var versions = (await new ListTemplates_Handler(db, s.Tenant).Handle(new ListTemplates_Query { FamilyId = v1.FamilyId }, default)).Data!;
        Assert.Equal(new[] { (2, true), (1, false) }, versions.Select(v => (v.Version, v.IsCurrent)).ToArray());

        var reread = await new ReadSupplierDocument_Handler(db, s.Tenant, s.Owner, new PdfPigTextReader(), new NoOcr())
            .Handle(new ReadSupplierDocument_Command { DocumentId = doc.DocumentId }, default);
        Assert.True(reread.IsSuccess, reread.Error);
        Assert.Equal((2, 20.00m, 3), (reread.Data!.TemplateVersion!.Value, reread.Data.Draft.FreightAmount, reread.Data.DraftVersion));
        Assert.Empty(reread.Data.Draft.UncertainFields);

        // A person matches both items; on approval the new matches are remembered for this supplier.
        var draft = reread.Data.Draft;
        draft.Lines[0].ProductVariantId = s.EmulsionId;
        draft.Lines[1].ProductVariantId = s.PuttyId;
        db.ChangeTracker.Clear();
        var saved = await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = doc.DocumentId, ExpectedVersion = 3, Draft = draft }, default);
        Assert.True(saved.IsSuccess, saved.Error);
        db.ChangeTracker.Clear();
        var approved = await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new ApproveSupplierDocument_Command { DocumentId = doc.DocumentId, Version = 4 }, default);
        Assert.True(approved.IsSuccess, approved.Error);
        Assert.Contains(approved.Data!.Events, e => e.Event == "AliasesLearned" && e.Message!.StartsWith("2 "));
        db.ChangeTracker.Clear();
        var aliases = (await new ListItemAliases_Handler(db, s.Tenant).Handle(new ListItemAliases_Query { SupplierId = s.SupplierId }, default)).Data!;
        Assert.Equal(new[] { ("EMULSION WHITE 4LTR", "Learned"), ("PUTTY 1KG", "Learned") }, aliases.Select(a => (a.SupplierItemText, a.Source)).ToArray());

        // Reading again after approval clears the approval.
        var afterApproval = await new ReadSupplierDocument_Handler(db, s.Tenant, s.Owner, new PdfPigTextReader(), new NoOcr())
            .Handle(new ReadSupplierDocument_Command { DocumentId = doc.DocumentId, TemplateId = v2.TemplateId }, default);
        Assert.Equal(("ReviewRequired", (int?)null), (afterApproval.Data!.Status, afterApproval.Data.ApprovedVersion));
        Assert.All(afterApproval.Data.Draft.Lines, l => Assert.NotNull(l.ProductVariantId));   // now matched by the learned aliases
    }

    [PostgreSqlC1Fact]
    public async Task An_inactive_template_is_not_used_by_itself()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-tpl-off");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var t = await SaveAsync(db, s, Rules());
        await new SetTemplateActive_Handler(db, s.Tenant).Handle(new SetTemplateActive_Command { FamilyId = t.FamilyId, IsActive = false }, default);
        db.ChangeTracker.Clear();

        var doc = await TakeInAsync(db, s, SyntheticBill("SPD/801"));
        Assert.Equal(("Manual", 1), (doc.ExtractionMethod, doc.DraftVersion));
        Assert.Equal(new[] { "Received", "TextRead", "ManualEntry" }, doc.Events.Select(e => e.Event).ToArray());

        var auto = await new ReadSupplierDocument_Handler(db, s.Tenant, s.Owner, new PdfPigTextReader(), new NoOcr())
            .Handle(new ReadSupplierDocument_Command { DocumentId = doc.DocumentId }, default);
        Assert.Equal(TemplateErrors.NotFound, auto.Code);
        db.ChangeTracker.Clear();
        var chosen = await new ReadSupplierDocument_Handler(db, s.Tenant, s.Owner, new PdfPigTextReader(), new NoOcr())
            .Handle(new ReadSupplierDocument_Command { DocumentId = doc.DocumentId, TemplateId = t.TemplateId }, default);
        Assert.True(chosen.IsSuccess, chosen.Error);
        Assert.Equal("SPD/801", chosen.Data!.Draft.BillNumber);

        db.ChangeTracker.Clear();
        var preview = await new TryTemplate_Handler(db, s.Tenant)
            .Handle(new TryTemplate_Query { SupplierId = s.SupplierId, DocumentId = doc.DocumentId, Rules = Rules() }, default);
        Assert.True(preview.Data!.MatchTextFound);
        Assert.Equal(2, preview.Data.Draft.Lines.Count);
    }
}
