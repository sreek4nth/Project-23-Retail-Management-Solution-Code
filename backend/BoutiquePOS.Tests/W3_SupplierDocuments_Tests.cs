using System.Text;
using BoutiquePOS.Application.Features.SupplierDocuments;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Documents;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W3 slice 5 (NR-13, NR-24; check W3-03): supplier documents. Only PDF/PNG/JPEG by their first bytes,
// within the size and page limits; the same file twice gives the first document back; taking in and
// editing create no stock or money; only an approved, unchanged draft posts, once, through the normal
// direct purchase; every step is in the processing log. Synthetic files and data only.
public class W3_SupplierDocuments_Tests
{
    private sealed class As : ICurrentUserContext
    {
        public As(Guid id, string role) { UserId = id; Role = role; }
        public Guid UserId { get; }
        public string Role { get; }
    }

    private sealed class NoAudit : IAuditLogService
    {
        public Task LogAsync(AuditAction action, string entityType, string description, Guid? entityId = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public void LogInTransaction(AuditAction action, string entityType, string description, Guid? entityId = null) { }
    }

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid SupplierId, Guid VariantId);

    private static DbContextOptions<BoutiqueDbContext> Options()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.Equal("boutiquepos_c1", new NpgsqlConnectionStringBuilder(cs).Database);
        return new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options;
    }

    private static async Task<Seeded> SeedAsync(DbContextOptions<BoutiqueDbContext> options, string label, int? maxPages = null)
    {
        var tid = Guid.NewGuid();
        var tenant = new TenantContext();
        tenant.SetTenant(tid, label + "-" + tid.ToString("N")[..8]);
        var owner = new As(Guid.NewGuid(), "BoutiqueOwner");
        await using var db = new BoutiqueDbContext(options, tenant);
        db.Users.Add(new User { Id = owner.UserId, TenantId = tid, Email = $"owner-{tid:N}@demo.test", PasswordHash = "x", FullName = "Demo Owner", Role = UserRole.BoutiqueOwner, IsActive = true });
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W3-5", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        var category = new Category { TenantId = tid, Name = "Paints" };
        var product = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 4L", ProductCode = "SEMU", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var variant = new ProductVariant { TenantId = tid, ProductId = product.Id, Sku = "SEMU-4L", CostPrice = 100m, SellingPrice = 160m, IsActive = true };
        db.Suppliers.Add(supplier);
        db.Categories.Add(category);
        db.Products.Add(product);
        db.ProductVariants.Add(variant);
        if (maxPages is int pages)
            db.ConfigurationValues.Add(new ConfigurationValue
            {
                TenantId = tid, Key = "documents.max_pages", Level = ConfigLevel.Group, ScopeId = Guid.Empty,
                Value = pages.ToString(), Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId,
            });
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, supplier.Id, variant.Id);
    }

    // Synthetic files: a tiny PDF with the given number of page objects, and the PNG signature.
    private static byte[] Pdf(int pages, string marker) =>
        Encoding.Latin1.GetBytes("%PDF-1.4\n" + string.Concat(Enumerable.Range(1, pages).Select(i => $"{i} 0 obj << /Type /Page >> endobj\n"))
                                 + "99 0 obj << /Type /Pages /Count " + pages + " >> endobj\n% " + marker + "\n%%EOF");

    private static readonly byte[] PngBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13 };

    // W3 slice 6: take-in reads the PDF text with the real local reader. These tiny synthetic "PDFs" have
    // no readable text layer, so they stay manual ("TextNotRead", then "ManualEntry").
    private static TakeInSupplierDocument_Handler TakeIn(BoutiqueDbContext db, Seeded s) => new(db, s.Tenant, s.Owner, new NotCalledPdfReader(), new NoOcr());

    // W4-0 (GAP-W3-001): PDF processing is OFF by default, so the PDF library must not be called at all.
    private sealed class NotCalledPdfReader : BoutiquePOS.Application.Common.Documents.IPdfTextReader
    {
        public Task<BoutiquePOS.Application.Common.Documents.PdfTextResult> ReadAsync(byte[] pdf, int maxPages, CancellationToken ct) =>
            throw new InvalidOperationException("PDF processing is off by default; the PDF reader must not be called.");
        public Task<BoutiquePOS.Application.Common.Documents.PdfImagesResult> PageImagesAsync(byte[] pdf, int maxPages, CancellationToken ct) =>
            throw new InvalidOperationException("PDF processing is off by default; the PDF reader must not be called.");
    }

    private static SupplierDocumentDraft Draft(Seeded s, string bill, Guid? variant) => new()
    {
        SupplierId = s.SupplierId, BillNumber = bill, BillDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
        Lines = new List<SupplierDocumentDraftLine>
        {
            new() { SupplierItemText = "EMULSION WHITE 4LTR", ProductVariantId = variant, Quantity = 10, UnitCost = 100m, TaxRate = 18m, TaxAmount = 180m },
        },
    };

    [PostgreSqlC1Fact]
    public async Task Files_are_checked_and_the_same_file_twice_returns_the_first_document()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-doc-in", maxPages: 3);
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        var first = await TakeIn(db, s).Handle(new TakeInSupplierDocument_Command { FileName = @"C:\scans\bill <1>.pdf", Content = Pdf(2, "a") }, default);
        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal("ReviewRequired", first.Data!.Status);
        Assert.Equal(("application/pdf", 2, "bill _1_.pdf", 1), (first.Data.ContentType, first.Data.PageCount!.Value, first.Data.FileName, first.Data.DraftVersion));
        Assert.Equal(64, first.Data.Sha256.Length);
        Assert.Equal(new[] { "Received", "TextNotRead", "ManualEntry" }, first.Data.Events.Select(e => e.Event).ToArray());
        Assert.Contains("switched off", first.Data.Events.Single(e => e.Event == "TextNotRead").Message);   // W4-0: off by default

        db.ChangeTracker.Clear();
        var again = await TakeIn(db, s).Handle(new TakeInSupplierDocument_Command { FileName = "other-name.pdf", Content = Pdf(2, "a") }, default);
        Assert.True(again.IsSuccess && again.Data!.IsDuplicate, again.Error);
        Assert.Equal(first.Data.DocumentId, again.Data.DocumentId);

        // A text file named .pdf, an empty file and a PDF over the page limit are refused; a PNG is accepted.
        var fake = await TakeIn(db, s).Handle(new TakeInSupplierDocument_Command { FileName = "bill.pdf", Content = Encoding.UTF8.GetBytes("not a pdf") }, default);
        Assert.Equal(SupplierDocumentErrors.Invalid, fake.Code);
        Assert.Equal(SupplierDocumentErrors.Invalid, (await TakeIn(db, s).Handle(new TakeInSupplierDocument_Command { FileName = "x.pdf", Content = Array.Empty<byte>() }, default)).Code);
        var tooLong = await TakeIn(db, s).Handle(new TakeInSupplierDocument_Command { FileName = "long.pdf", Content = Pdf(4, "b") }, default);
        Assert.Equal(SupplierDocumentErrors.TooLarge, tooLong.Code);
        var png = await TakeIn(db, s).Handle(new TakeInSupplierDocument_Command { FileName = "scan.png", Content = PngBytes }, default);
        Assert.True(png.IsSuccess, png.Error);
        Assert.Equal("image/png", png.Data!.ContentType);

        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.SupplierDocuments.AsNoTracking().CountAsync());
        Assert.Equal(2, await db.SupplierDocumentFiles.AsNoTracking().CountAsync());
        Assert.Contains(await db.SupplierDocumentEvents.AsNoTracking().Where(e => e.SupplierDocumentId == first.Data.DocumentId).Select(e => e.Event).ToListAsync(),
            e => e == "DuplicateFile");
        // Taking in creates no stock or money.
        Assert.Equal(0, await db.InventoryLedger.AsNoTracking().CountAsync());
        Assert.Equal(0, await db.SupplierLedgers.AsNoTracking().CountAsync());

        var file = await new GetSupplierDocumentFile_Handler(db, s.Tenant).Handle(new GetSupplierDocumentFile_Query { DocumentId = first.Data.DocumentId }, default);
        Assert.Equal(Pdf(2, "a"), file.Data.Content);
    }

    [PostgreSqlC1Fact]
    public async Task Only_an_approved_unchanged_draft_posts_once()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-doc-post");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var doc = (await TakeIn(db, s).Handle(new TakeInSupplierDocument_Command { FileName = "spd-501.pdf", Content = Pdf(1, "post") }, default)).Data!;
        var id = doc.DocumentId;

        // Not approved yet: no posting.
        Assert.Equal(SupplierDocumentErrors.NotApproved, (await new PostSupplierDocument_Handler(db, s.Tenant, s.Owner, new NoAudit())
            .Handle(new PostSupplierDocument_Command { DocumentId = id }, default)).Code);

        // A line not matched to our item cannot be approved.
        db.ChangeTracker.Clear();
        var v2 = await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = id, ExpectedVersion = 1, Draft = Draft(s, "SPD/501", null) }, default);
        Assert.True(v2.IsSuccess, v2.Error);
        Assert.Equal(2, v2.Data!.DraftVersion);
        Assert.Contains(v2.Data.Problems, p => p.Contains("choose our item"));
        db.ChangeTracker.Clear();
        Assert.Equal(SupplierDocumentErrors.Invalid, (await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new ApproveSupplierDocument_Command { DocumentId = id, Version = 2 }, default)).Code);

        // Matched and approved; then an edit clears the approval; a stale version is refused.
        db.ChangeTracker.Clear();
        await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = id, ExpectedVersion = 2, Draft = Draft(s, "SPD/501", s.VariantId) }, default);
        db.ChangeTracker.Clear();
        var approved = await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner).Handle(new ApproveSupplierDocument_Command { DocumentId = id, Version = 3 }, default);
        Assert.True(approved.IsSuccess, approved.Error);
        Assert.Equal(("Approved", 3), (approved.Data!.Status, approved.Data.ApprovedVersion!.Value));
        db.ChangeTracker.Clear();
        var stale = await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = id, ExpectedVersion = 2, Draft = Draft(s, "SPD/501", s.VariantId) }, default);
        Assert.Equal(SupplierDocumentErrors.StaleVersion, stale.Code);
        db.ChangeTracker.Clear();
        var edited = await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = id, ExpectedVersion = 3, Draft = Draft(s, "SPD/501", s.VariantId) }, default);
        Assert.Equal(("ReviewRequired", (int?)null), (edited.Data!.Status, edited.Data.ApprovedVersion));
        db.ChangeTracker.Clear();
        Assert.Equal(SupplierDocumentErrors.StaleVersion, (await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new ApproveSupplierDocument_Command { DocumentId = id, Version = 3 }, default)).Code);
        db.ChangeTracker.Clear();
        Assert.True((await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new ApproveSupplierDocument_Command { DocumentId = id, Version = 4 }, default)).IsSuccess);
        Assert.Equal(0, await db.InventoryLedger.AsNoTracking().CountAsync());   // still nothing posted

        // Two posts at once on independent sessions: one posting, both see the same result.
        async Task<SupplierDocument_Response> PostAsync()
        {
            await using var other = new BoutiqueDbContext(options, s.Tenant);
            var r = await new PostSupplierDocument_Handler(other, s.Tenant, s.Owner, new NoAudit()).Handle(new PostSupplierDocument_Command { DocumentId = id }, default);
            Assert.True(r.IsSuccess, r.Error);
            return r.Data!;
        }
        var results = await Task.WhenAll(PostAsync(), PostAsync());
        Assert.All(results, r => Assert.Equal("Posted", r.Status));
        Assert.Equal(results[0].PostedSupplierBillId, results[1].PostedSupplierBillId);

        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.SupplierBills.AsNoTracking().CountAsync());
        Assert.Equal(1180m, await db.SupplierLedgers.AsNoTracking().SumAsync(l => l.AmountDelta));
        Assert.Equal(10m, (await db.InventoryStocks.AsNoTracking().SingleAsync()).QuantityOnHand);
        // Posted documents cannot change or be rejected.
        Assert.Equal(SupplierDocumentErrors.AlreadyPosted, (await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = id, ExpectedVersion = 5, Draft = Draft(s, "SPD/501", s.VariantId) }, default)).Code);
        db.ChangeTracker.Clear();
        Assert.Equal(SupplierDocumentErrors.AlreadyPosted, (await new RejectSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new RejectSupplierDocument_Command { DocumentId = id, Reason = "late" }, default)).Code);

        var log = (await new GetSupplierDocument_Handler(db, s.Tenant).Handle(new GetSupplierDocument_Query { DocumentId = id }, default)).Data!.Events.Select(e => e.Event).ToList();
        Assert.Equal(new[] { "Received", "TextNotRead", "ManualEntry", "DraftSaved", "DraftSaved", "Approved", "AliasesLearned", "DraftSaved", "ApprovalCleared", "Approved", "Posted" }, log);
    }

    [PostgreSqlC1Fact]
    public async Task A_second_document_for_the_same_bill_is_a_duplicate_and_a_failed_post_is_logged()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-doc-dup");
        await using var db = new BoutiqueDbContext(options, s.Tenant);

        async Task<Guid> ApprovedDocAsync(string marker)
        {
            var d = (await TakeIn(db, s).Handle(new TakeInSupplierDocument_Command { FileName = marker + ".pdf", Content = Pdf(1, marker) }, default)).Data!;
            db.ChangeTracker.Clear();
            await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
                .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = d.DocumentId, ExpectedVersion = 1, Draft = Draft(s, "SPD/777", s.VariantId) }, default);
            db.ChangeTracker.Clear();
            var a = await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner).Handle(new ApproveSupplierDocument_Command { DocumentId = d.DocumentId, Version = 2 }, default);
            Assert.True(a.IsSuccess, a.Error);
            db.ChangeTracker.Clear();
            return d.DocumentId;
        }

        var one = await ApprovedDocAsync("first-scan");
        var two = await ApprovedDocAsync("second-scan");   // a different file of the same bill
        var posted = await new PostSupplierDocument_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new PostSupplierDocument_Command { DocumentId = one }, default);
        Assert.True(posted.IsSuccess, posted.Error);

        db.ChangeTracker.Clear();
        var dup = await new PostSupplierDocument_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new PostSupplierDocument_Command { DocumentId = two }, default);
        Assert.False(dup.IsSuccess);
        Assert.Equal("duplicate_bill", dup.Code);

        db.ChangeTracker.Clear();
        var second = (await new GetSupplierDocument_Handler(db, s.Tenant).Handle(new GetSupplierDocument_Query { DocumentId = two }, default)).Data!;
        Assert.Equal("Approved", second.Status);
        Assert.Contains(second.Events, e => e.Event == "PostFailed" && e.Message!.Contains("already recorded"));
        Assert.Contains(second.Problems, p => p.Contains("duplicate"));
        Assert.Equal(1, await db.SupplierBills.AsNoTracking().CountAsync());

        var rejected = await new RejectSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new RejectSupplierDocument_Command { DocumentId = two, Reason = "Second scan of bill SPD/777" }, default);
        Assert.Equal("Rejected", rejected.Data!.Status);
        var list = await new ListSupplierDocuments_Handler(db, s.Tenant).Handle(new ListSupplierDocuments_Query { Status = SupplierDocumentStatus.Rejected }, default);
        Assert.Equal(("SPD/777", 1), (list.Data!.Items.Single().BillNumber, list.Data.TotalCount));
    }
}
