using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Operations;
using BoutiquePOS.Application.Features.SupplierDocuments;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Documents;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Entities.Supplier;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Documents;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

// W3 slice 8 (UX-04; DOC-12, DOC-13, DOC-18; check W3-04): the invoice review workspace. For the saved
// draft the server shows matched and not-matched lines (with possible items, never chosen for the
// person), paid and free quantities with stock now and after posting, its own bill total against the
// printed total, and a costing preview made with the same calculation as posting but never saved.
//
// SYNTHETIC WORKSHEET - NOT ACCOUNTANT-APPROVED (DEC-04 open). Rules set for this test only:
// charges by value, GST recoverable, remainder to the largest line. Bill: emulsion 10 x 100.00 + tax 180.00,
// putty 5 x 40.00 + tax 36.00, freight 20.00; total 1436.00. Freight shared by value 1000 : 200 =
// 16.67 + 3.33. Landed: emulsion 1016.67 (101.6670 per unit), putty 203.33 (40.6660 per unit).
public class W3_ReviewWorkspace_Tests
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

    private sealed record Seeded(TenantContext Tenant, As Owner, Guid SupplierId, Guid EmulsionId, Guid PuttyId);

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
        var supplier = new Supplier { TenantId = tid, SupplierCode = "SUP-W3-8", Name = "Synthetic Paint Distributors", IsActive = true, CreatedByUserId = owner.UserId };
        var category = new Category { TenantId = tid, Name = "Paints" };
        var emulsion = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic emulsion 4L", ProductCode = "SEMU", HsnCode = "3209", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var putty = new Product { TenantId = tid, CategoryId = category.Id, Name = "Synthetic putty 1kg", ProductCode = "SPUT", HsnCode = "3214", GstRate = 18m, IsTaxInclusive = true, IsActive = true };
        var emulsionVariant = new ProductVariant { TenantId = tid, ProductId = emulsion.Id, Sku = "SEMU-4L", CostPrice = 100m, SellingPrice = 160m, IsActive = true };
        var puttyVariant = new ProductVariant { TenantId = tid, ProductId = putty.Id, Sku = "SPUT-1K", CostPrice = 40m, SellingPrice = 60m, IsActive = true };
        db.Suppliers.Add(supplier);
        db.Categories.Add(category);
        db.Products.AddRange(emulsion, putty);
        db.ProductVariants.AddRange(emulsionVariant, puttyVariant);
        foreach (var (key, value) in new[] { ("purchase.charges_allocation", "by_value"), ("purchase.gst_in_cost", "recoverable"), ("purchase.allocation_remainder", "largest_line") })
            db.ConfigurationValues.Add(new ConfigurationValue { TenantId = tid, Key = key, Level = ConfigLevel.Group, ScopeId = Guid.Empty, Value = value, Version = 1, IsCurrent = true, ChangedByUserId = owner.UserId });
        await db.SaveChangesAsync();
        return new Seeded(tenant, owner, supplier.Id, emulsionVariant.Id, puttyVariant.Id);
    }

    private static SupplierDocumentDraft Draft(Seeded s, Guid? putty, decimal printed = 1436.00m) => new()
    {
        SupplierId = s.SupplierId, BillNumber = "SPD/1001", BillDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
        FreightAmount = 20.00m, PrintedTotal = printed,
        Lines = new List<SupplierDocumentDraftLine>
        {
            new() { SupplierItemText = "EMULSION WHITE 4LTR", ProductVariantId = s.EmulsionId, Quantity = 10, UnitCost = 100.00m, TaxRate = 18m, TaxAmount = 180.00m },
            new() { SupplierItemText = "PUTTY 1KG", ProductVariantId = putty, Quantity = 5, UnitCost = 40.00m, TaxRate = 18m, TaxAmount = 36.00m },
        },
    };

    private static async Task<(Guid Id, int Version)> DocumentAsync(BoutiqueDbContext db, Seeded s, string marker, SupplierDocumentDraft draft)
    {
        var bytes = System.Text.Encoding.Latin1.GetBytes("%PDF-1.4\n% synthetic " + marker + "\n%%EOF");
        var doc = (await new TakeInSupplierDocument_Handler(db, s.Tenant, s.Owner, new PdfPigTextReader(), new NoOcr())
            .Handle(new TakeInSupplierDocument_Command { FileName = marker + ".pdf", Content = bytes }, default)).Data!;
        db.ChangeTracker.Clear();
        var saved = await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = doc.DocumentId, ExpectedVersion = doc.DraftVersion, Draft = draft }, default);
        Assert.True(saved.IsSuccess, saved.Error);
        db.ChangeTracker.Clear();
        return (doc.DocumentId, saved.Data!.DraftVersion);
    }

    private static async Task<SupplierDocumentReview> ReviewAsync(BoutiqueDbContext db, Seeded s, Guid id)
    {
        var r = await new GetSupplierDocumentReview_Handler(db, s.Tenant).Handle(new GetSupplierDocumentReview_Query { DocumentId = id }, default);
        Assert.True(r.IsSuccess, r.Error);
        return r.Data!;
    }

    [PostgreSqlC1Fact]
    public async Task The_workspace_shows_matching_quantities_totals_and_a_costing_preview()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-review");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var (id, version) = await DocumentAsync(db, s, "review", Draft(s, putty: null));

        var review = await ReviewAsync(db, s, id);
        Assert.Equal((version, 1, 1), (review.DraftVersion, review.MatchedLines, review.NotMatchedLines));
        var emulsion = review.Lines[0];
        Assert.Equal(("Matched", 10, 0m, 10m), (emulsion.Match, emulsion.PaidQuantity, emulsion.StockNow!.Value, emulsion.StockAfterPosting!.Value));
        var putty = review.Lines[1];
        Assert.Equal("NotMatched", putty.Match);
        Assert.Null(putty.ProductVariantId);                                       // never chosen for the person
        Assert.Equal(s.PuttyId, putty.Suggestions.First().ProductVariantId);       // offered first: "PUTTY" and "1KG" both match
        Assert.DoesNotContain(putty.Suggestions, x => x.ProductVariantId == s.EmulsionId);

        Assert.Equal((1416.00m, 20.00m, 1436.00m, 1436.00m, 0.00m), (review.LinesTotal, review.Charges, review.ServerTotal, review.PrintedTotal!.Value, review.Difference!.Value));
        Assert.StartsWith("Preview (not saved): Allocated", review.CostingStatus);
        Assert.Equal((16.67m, 1016.67m, 101.6670m), (emulsion.AllocatedCharges!.Value, emulsion.LandedValue!.Value, emulsion.LandedUnitCost!.Value));
        Assert.Equal((3.33m, 203.33m, 40.6660m), (putty.AllocatedCharges!.Value, putty.LandedValue!.Value, putty.LandedUnitCost!.Value));
        Assert.Equal(0m, emulsion.IncludedTax);
        Assert.Contains(review.Problems, p => p.Contains("PUTTY 1KG") && p.Contains("choose our item"));

        // Looking at the workspace saves nothing.
        Assert.Equal(0, await db.SupplierBills.AsNoTracking().CountAsync());
        Assert.Equal(0, await db.InventoryLedger.AsNoTracking().CountAsync());
        Assert.Equal(0, await db.SupplierLedgers.AsNoTracking().CountAsync());
    }

    [PostgreSqlC1Fact]
    public async Task A_printed_total_that_differs_blocks_approval_and_posted_documents_show_no_preview()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-review-total");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var (id, version) = await DocumentAsync(db, s, "total", Draft(s, s.PuttyId, printed: 1500.00m));

        var review = await ReviewAsync(db, s, id);
        Assert.Equal(64.00m, review.Difference);
        Assert.Contains(review.Problems, p => p.Contains("1500.00") && p.Contains("1436.00"));
        var refused = await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new ApproveSupplierDocument_Command { DocumentId = id, Version = version }, default);
        Assert.False(refused.IsSuccess);

        // Corrected to the printed figure on the paper bill: approve, post once.
        db.ChangeTracker.Clear();
        var fixedDraft = await new SaveSupplierDocumentDraft_Handler(db, s.Tenant, s.Owner)
            .Handle(new SaveSupplierDocumentDraft_Command { DocumentId = id, ExpectedVersion = version, Draft = Draft(s, s.PuttyId) }, default);
        db.ChangeTracker.Clear();
        Assert.True((await new ApproveSupplierDocument_Handler(db, s.Tenant, s.Owner)
            .Handle(new ApproveSupplierDocument_Command { DocumentId = id, Version = fixedDraft.Data!.DraftVersion }, default)).IsSuccess);
        db.ChangeTracker.Clear();
        var posted = await new PostSupplierDocument_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new PostSupplierDocument_Command { DocumentId = id }, default);
        Assert.True(posted.IsSuccess, posted.Error);

        db.ChangeTracker.Clear();
        var after = await ReviewAsync(db, s, id);
        Assert.False(after.CostingIsPreview);
        Assert.All(after.Lines, l => Assert.Null(l.LandedValue));
        Assert.Equal(10m, after.Lines[0].StockNow);   // stock was added once by posting
        Assert.Empty(after.Problems);
        var bill = await db.SupplierBills.AsNoTracking().SingleAsync();
        Assert.Equal(1436.00m, bill.GrandTotal);

        // W3-10 (manual check): Operation status shows the posting's reference. Posting again changes nothing.
        db.ChangeTracker.Clear();
        Assert.True((await new PostSupplierDocument_Handler(db, s.Tenant, s.Owner, new NoAudit()).Handle(new PostSupplierDocument_Command { DocumentId = id }, default)).IsSuccess);
        db.ChangeTracker.Clear();
        var key = PostSupplierDocument_Handler.JournalKey(id);
        var stored = await db.PostedOperations.AsNoTracking().SingleAsync(p => p.OperationKey == key);
        Assert.Equal(OperationJournal.SupplierDocumentPost, stored.OperationType);
        var item = new OperationItem { OperationKey = key, OperationType = OperationJournal.SupplierDocumentPost };
        ListOperations_Handler.DescribeResult(item, stored.ResponseJson);
        Assert.Matches(@"^Supplier document .+ \(Posted\)$", item.Reference);
        Assert.Equal(("supplierDocument", (Guid?)id), (item.RecordKind, item.RecordId));
        Assert.Equal(1, await db.SupplierBills.AsNoTracking().CountAsync());
    }

    [PostgreSqlC1Fact]
    public async Task The_review_queue_counts_statuses_and_lists_the_oldest_first()
    {
        var options = Options();
        var s = await SeedAsync(options, "w3-review-queue");
        await using var db = new BoutiqueDbContext(options, s.Tenant);
        var (first, _) = await DocumentAsync(db, s, "q1", Draft(s, putty: null));
        var (second, _) = await DocumentAsync(db, s, "q2", Draft(s, s.PuttyId));
        var (third, _) = await DocumentAsync(db, s, "q3", Draft(s, s.PuttyId));
        await new RejectSupplierDocument_Handler(db, s.Tenant, s.Owner).Handle(new RejectSupplierDocument_Command { DocumentId = third, Reason = "Synthetic duplicate" }, default);
        db.ChangeTracker.Clear();

        var queue = (await new ListSupplierDocuments_Handler(db, s.Tenant)
            .Handle(new ListSupplierDocuments_Query { Status = SupplierDocumentStatus.ReviewRequired }, default)).Data!;
        Assert.Equal(new[] { first, second }, queue.Items.Select(i => i.DocumentId).ToArray());
        Assert.Equal((2, 1, 0), (queue.Items[0].LineCount, queue.Items[0].NotMatchedCount, queue.Items[0].ToCheckCount));
        Assert.Equal(2, queue.StatusCounts["ReviewRequired"]);
        Assert.Equal(1, queue.StatusCounts["Rejected"]);
    }
}
