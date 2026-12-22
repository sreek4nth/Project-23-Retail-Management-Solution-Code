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
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W3 slice 7 (NR-13; DOC-12, DOC-14; check W3-03): scanned bills and photos read with OCR (Tesseract,
// run as a separate program on the server). Words the OCR is not sure of mark the values that use them
// "to check", and such a draft cannot be approved until a person has checked them. SYNTHETIC SAMPLES
// ONLY (DEC-05): Fixtures/w3-synthetic-bill.png and w3-synthetic-scan.pdf were drawn for these tests
// (invented supplier, GSTIN-like text, items and amounts).
public class W3_Ocr_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid SupplierId, Guid EmulsionId, Guid PuttyId);

    private const string BillText =
        "SYNTHETIC PAINT DISTRIBUTORS GSTIN 29AAAAAO0000A1Z5\nInvoice No: SPD/901 Date: 20-12-2026\nEMULSION WHITE 4LTR 10 100.00 18 180.00\n" +
        "PUTTY 1KG 5 40.00 18 36.00\nFreight 20.00\nTotal 1436.00";

    private static SupplierTemplateRules Rules() => new()
    {
        MatchText = "SYNTHETIC PAINT DISTRIBUTORS",
        BillNumberPattern = @"Invoice No:\s*(?<v>\S+)",
        BillDatePattern = @"Date:\s*(?<v>\d{2}-\d{2}-\d{4})",
        LinePattern = @"^(?<item>[A-Z][A-Z0-9 ]*?)\s+(?<qty>\d+)\s+(?<rate>[\d,]+\.\d{2})\s+(?<gst>\d+)\s+(?<tax>[\d,]+\.\d{2})$",
        FreightPattern = @"Freight\s+(?<v>[\d,.]+)",
        TotalPattern = @"Total\s+(?<v>[\d,.]+)",
    };

    // ── No database, no Tesseract ────────────────────────────────────────────────────────────

    [Fact]
    public void Tesseract_tsv_becomes_lines_and_unsure_words()
    {
        const string tsv =
            "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n" +
            "1\t1\t0\t0\t0\t0\t0\t0\t1240\t360\t-1\t\n" +
            "5\t1\t1\t1\t1\t1\t40\t30\t100\t20\t96.4\tInvoice\n" +
            "5\t1\t1\t1\t1\t2\t150\t30\t40\t20\t93.2\tNo:\n" +
            "5\t1\t1\t1\t1\t3\t200\t30\t90\t20\t41.0\tSPD/9O1\n" +
            "5\t1\t1\t1\t2\t1\t40\t80\t90\t20\t95.0\tTotal\n" +
            "5\t1\t1\t1\t2\t2\t140\t80\t90\t20\t95.0\t1436.00\n";
        var (text, low) = OcrTsv.Parse(tsv);
        Assert.Equal("Invoice No: SPD/9O1\nTotal 1436.00", text);
        Assert.Equal(new[] { "SPD/9O1" }, low);
    }

    [Fact]
    public void Image_size_is_checked_before_reading()
    {
        Assert.Equal((1240, 360), ImageCheck.Size(TestTesseract.Fixture("w3-synthetic-bill.png")));
        byte[] jpeg =
        {
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
            0xFF, 0xC0, 0x00, 0x11, 0x08, 0x01, 0x68, 0x04, 0xD8, 0x03, 0x01, 0x22, 0x00,
        };
        Assert.Equal((1240, 360), ImageCheck.Size(jpeg));
        var huge = (byte[])TestTesseract.Fixture("w3-synthetic-bill.png").Clone();
        huge[16] = 0; huge[17] = 0; huge[18] = 0x27; huge[19] = 0x10;   // width 10000
        huge[20] = 0; huge[21] = 0; huge[22] = 0x27; huge[23] = 0x10;   // height 10000
        Assert.Contains("too large", ImageCheck.Refusal(huge));
        Assert.NotNull(ImageCheck.Refusal(new byte[] { 0x25, 0x50, 0x44, 0x46 }));
    }

    [Fact]
    public void Values_that_use_unsure_words_are_marked_to_check()
    {
        var read = DocumentReading.Apply(Rules(), BillText, new[] { "100.00", "SPD/901" });
        Assert.Contains("billNumber", read.Draft.UncertainFields);
        Assert.Contains("lines[0]", read.Draft.UncertainFields);
        Assert.DoesNotContain("lines[1]", read.Draft.UncertainFields);
        Assert.Contains(read.Notes, n => n.StartsWith("1 item line(s)"));
        Assert.Equal(100.00m, read.Draft.Lines[0].UnitCost);   // the value is kept for the person to check
        Assert.Empty(DocumentReading.Apply(Rules(), BillText).Draft.UncertainFields);
    }

    // ── With Tesseract (CI installs it) ──────────────────────────────────────────────────────

    [TesseractFact]
    public async Task Tesseract_reads_the_synthetic_bill_image()
    {
        var ocr = TestTesseract.Engine();
        Assert.True(await ocr.IsAvailableAsync(default));
        var result = await ocr.ReadAsync(TestTesseract.Fixture("w3-synthetic-bill.png"), default);
        Assert.True(result.Success, result.Error);
        Assert.Contains("Invoice No: SPD/901 Date: 20-12-2026", result.Text);
        var read = DocumentReading.Apply(Rules(), result.Text, result.LowConfidenceWords);
        Assert.Equal(("SPD/901", 2, 20.00m), (read.Draft.BillNumber, read.Draft.Lines.Count, read.Draft.FreightAmount));
        Assert.Equal((10, 100.00m, 180.00m), (read.Draft.Lines[0].Quantity, read.Draft.Lines[0].UnitCost, read.Draft.Lines[0].TaxAmount));
        Assert.DoesNotContain("total", read.Draft.UncertainFields);
    }

    [TesseractFact]
    public async Task A_scanned_pdf_gives_its_page_image_to_ocr()
    {
        var pdf = TestTesseract.Fixture("w3-synthetic-scan.pdf");
        var text = await new PdfPigTextReader().ReadAsync(pdf, 10, default);
        Assert.False(text.Success);
        Assert.True(text.NoTextLayer);
        var images = await new PdfPigTextReader().PageImagesAsync(pdf, 10, default);
        Assert.True(images.Success, images.Error);
        Assert.Single(images.Images);
        Assert.Equal((1240, 360), ImageCheck.Size(images.Images[0]));
        var result = await TestTesseract.Engine().ReadAsync(images.Images[0], default);
        Assert.Contains("PUTTY 1KG 5 40.00 18 36.00", result.Text);
    }

    [Fact]
    public async Task A_missing_tesseract_is_reported_not_thrown()
    {
        var missing = new TesseractOcrEngine(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Ocr:TesseractPath"] = "/no/such/tesseract-" + Guid.NewGuid().ToString("N") }).Build());
        Assert.False(await missing.IsAvailableAsync(default));
        var result = await missing.ReadAsync(TestTesseract.Fixture("w3-synthetic-bill.png"), default);
        Assert.False(result.Success);
        Assert.Contains("not installed", result.Error);
    }

    // ── With the database ────────────────────────────────────────────────────────────────────

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    // OCR is off by default (W3-7 assessment); these tests switch it on unless they test "off".
    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label, string? ocrSetting = "on")
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W3-7", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        var category = new Category { TenantId = tid, Name = "Paints" };
        var emulsion = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 4L", ProductCode = "SEMU", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var putty = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic putty 1kg", ProductCode = "SPUT", HsnCode = "3214", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var emulsionVariant = new ProductVariant { TenantId = tid, ProductId = emulsion.Id, Sku = "SEMU-4L", CostPrice = 100m, SellingPrice = 160m, IsActive = true };
        var puttyVariant = new ProductVariant { TenantId = tid, ProductId = putty.Id, Sku = "SPUT-1K", CostPrice = 40m, SellingPrice = 60m, IsActive = true };
        db.Suppliers.Add(supplier);
        db.Categories.Add(category);
        db.Products.AddRange(emulsion, putty);
        db.ProductVariants.AddRange(emulsionVariant, puttyVariant);
        // W4-0: PDF processing is OFF by default (GAP-W3-001); scanned-PDF tests switch it on.
        db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "documents.pdf_text_reading", Level = ConfigLevel.Group, ScopeId = Guid.Empty, Value = "on", Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
        if (ocrSetting is not null)
            db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = "documents.ocr", Level = ConfigLevel.Group, ScopeId = Guid.Empty, Value = ocrSetting, Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
        await db.SaveChangesAsync();
        var template = await new SaveTemplate_Handler(db, tenant, owner)
            .Handle(new SaveTemplate_Command { SupplierId = supplier.Id, Name = "Synthetic scanned bill", Rules = Rules() }, default);
        Assert.True(template.IsSuccess, template.Error);
        return new Seeded(tenant, owner, supplier.Id, emulsionVariant.Id, puttyVariant.Id);
    }

    private static async Task<SupplierDocument_Response> TakeInAsync(BoutiqueDbContext db, Seeded s, string fixture, IOcrEngine ocr)
    {
        db.ChangeTracker.Clear();
        var r = await new TakeInSupplierDocument_Handler(db, s.Tenant, s.Owner, new PdfPigTextReader(), ocr)
            .Handle(new TakeInSupplierDocument_Command { FileName = fixture, Content = TestTesseract.Fixture(fixture) }, default);
        Assert.True(r.IsSuccess, r.Error);
        db.ChangeTracker.Clear();
        return r.Data!;
    }

    [PostgreSqlC1TesseractFact]
    public async Task A_scanned_pdf_and_a_photo_are_read_into_drafts_for_review()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-ocr-real");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        var scan = await TakeInAsync(db, s, "w3-synthetic-scan.pdf", TestTesseract.Engine());
        var events = scan.Events.Select(e => e.Event).ToList();
        Assert.Equal(new[] { "Received", "TextNotRead", "OcrRead", "TemplateRead" }, events.Where(e => e != "ReadNote").ToArray());
        Assert.Equal(("ReviewRequired", "OCR+Template", "SPD/901"), (scan.Status, scan.ExtractionMethod, scan.Draft.BillNumber));
        Assert.Equal(new[] { 10, 5 }, scan.Draft.Lines.Select(l => l.Quantity).ToArray());

        var photo = await TakeInAsync(db, s, "w3-synthetic-bill.png", TestTesseract.Engine());
        Assert.Equal(new[] { "Received", "OcrRead", "TemplateRead" }, photo.Events.Select(e => e.Event).Where(e => e != "ReadNote").ToArray());
        Assert.Equal("SPD/901", photo.Draft.BillNumber);
        // Reading creates no stock and no money.
        Assert.Equal(0, await db.InventoryLedger.AsNoTracking().CountAsync());
        Assert.Equal(0, await db.SupplierLedgers.AsNoTracking().CountAsync());
    }

    [PostgreSqlC1Fact]
    public async Task Unsure_words_block_approval_until_a_person_has_checked_them()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-ocr-unsure");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var ocr = new FixedOcr(BillText, "100.00");
        var doc = await TakeInAsync(db, s, "w3-synthetic-bill.png", ocr);
        Assert.Equal(1, ocr.Calls);
        Assert.Equal("OCR+Template", doc.ExtractionMethod);
        Assert.Equal(new[] { "lines[0]" }, doc.Draft.UncertainFields.ToArray());
        Assert.Contains(doc.Problems, p => p.StartsWith("Check the uncertain fields"));

        // A person matches the items; the unsure line is still not checked: approval is refused.
        var draft = doc.Draft;
        draft.Lines[0].ProductVariantId = s.EmulsionId;
        draft.Lines[1].ProductVariantId = s.PuttyId;
        var saved = await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = doc.DocumentId, ExpectedVersion = doc.DraftVersion, Draft = draft }, default);
        db.ChangeTracker.Clear();
        var refused = await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new ApproveSupplierDocument_Command { DocumentId = doc.DocumentId, Version = saved.Data!.DraftVersion }, default);
        Assert.False(refused.IsSuccess);
        Assert.Contains("uncertain", refused.Error);

        // After checking the line against the file, the person clears the mark; now it can be approved.
        draft.UncertainFields.Clear();
        db.ChangeTracker.Clear();
        var checkedDraft = await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = doc.DocumentId, ExpectedVersion = saved.Data.DraftVersion, Draft = draft }, default);
        db.ChangeTracker.Clear();
        var approved = await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new ApproveSupplierDocument_Command { DocumentId = doc.DocumentId, Version = checkedDraft.Data!.DraftVersion }, default);
        Assert.True(approved.IsSuccess, approved.Error);
        Assert.Equal(0, await db.InventoryLedger.AsNoTracking().CountAsync());   // approved, not posted
    }

    [PostgreSqlC1Fact]
    public async Task Ocr_is_off_unless_switched_on()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-ocr-off", ocrSetting: null);   // nothing saved: the default (off)
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var ocr = new FixedOcr(BillText);
        var doc = await TakeInAsync(db, s, "w3-synthetic-bill.png", ocr);
        Assert.Equal(0, ocr.Calls);
        Assert.Equal(("Manual", 1), (doc.ExtractionMethod, doc.DraftVersion));
        Assert.Equal(new[] { "Received", "ManualEntry" }, doc.Events.Select(e => e.Event).ToArray());
    }
}
