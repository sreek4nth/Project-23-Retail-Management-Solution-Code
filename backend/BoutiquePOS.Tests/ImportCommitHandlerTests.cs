using BoutiquePOS.Application.Features.Catalog.Import;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.MultiTenancy;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BoutiquePOS.Tests;

public class ImportCommitHandlerTests
{
    private sealed class TestUserContext : ICurrentUserContext
    {
        public Guid UserId { get; init; } = Guid.NewGuid();
        public string Role { get; init; } = "BoutiqueOwner";
    }

    private static (string Cs, string Suffix) GetConfig()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        Assert.False(string.IsNullOrWhiteSpace(cs));
        var b = new NpgsqlConnectionStringBuilder(cs);
        Assert.True(
            string.Equals("boutiquepos_c1", b.Database, StringComparison.OrdinalIgnoreCase),
            "Integration tests must use boutiquepos_c1.");
        return (cs!, Guid.NewGuid().ToString("N")[..8]);
    }

    private static TenantContext NewTenant(Guid tid, string suffix)
    {
        var t = new TenantContext();
        t.SetTenant(tid, "c3-commit-" + suffix);
        return t;
    }

    private static BoutiqueDbContext NewDb(string cs, Guid tid, string suffix)
    {
        return new BoutiqueDbContext(
            new DbContextOptionsBuilder<BoutiqueDbContext>().UseNpgsql(cs).Options,
            NewTenant(tid, suffix));
    }

    private static async Task SeedCategoryAndBrand(BoutiqueDbContext db, Guid tid, string suffix)
    {
        db.Categories.Add(new Category { TenantId = tid, Name = "Cat-" + suffix });
        db.Brands.Add(new Brand { TenantId = tid, Name = "Brand-" + suffix });
        await db.SaveChangesAsync();
    }

    private static ImportRowInput MakeRow(int rowNumber, string sku, string categoryName,
        string? barcode = null, decimal? stock = null)
    {
        return new ImportRowInput
        {
            RowNumber = rowNumber,
            ProductCode = "PC-" + sku,
            ProductName = "Product " + sku,
            CategoryName = categoryName,
            BrandName = null,
            HsnCode = "6109",
            GstRate = 5m,
            TaxInclusive = false,
            Sku = sku,
            Size = "M",
            Color = "Blue",
            CostPrice = 100m,
            SellingPrice = 150m,
            Barcode = barcode,
            StockQuantity = stock
        };
    }

    private static async Task<(ImportPreview_Response Preview, Guid BatchId, string Hash)>
        RunPreview(BoutiqueDbContext db, Guid tid, string suffix, List<ImportRowInput> rows)
    {
        var handler = new ImportPreview_Handler(db, NewTenant(tid, suffix));
        var result = await handler.Handle(new ImportPreview_Query { Rows = rows }, CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        return (result.Data!, result.Data!.PreviewBatchId, result.Data.BatchHash);
    }

    [PostgreSqlC1Fact]
    public async Task Commit_ValidBatch_InsertsAllRows_WithStockLedger()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedCategoryAndBrand(db, tid, suffix);
        var catName = "Cat-" + suffix;

        var rows = new List<ImportRowInput>
        {
            MakeRow(1, "SKU-A-" + suffix, catName, "BAR-A-" + suffix, 5m),
            MakeRow(2, "SKU-B-" + suffix, catName, "BAR-B-" + suffix, null)
        };

        var (preview, batchId, hash) = await RunPreview(db, tid, suffix, rows);

        var user = new TestUserContext();
        var commitHandler = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);
        var commitResult = await commitHandler.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = hash, Rows = rows },
            CancellationToken.None);

        Assert.True(commitResult.IsSuccess);
        Assert.NotNull(commitResult.Data);
        Assert.Equal(2, commitResult.Data!.ImportedRows);

        // Two products, two variants
        Assert.Equal(2, await db.Products.IgnoreQueryFilters().CountAsync(p => p.TenantId == tid));
        Assert.Equal(2, await db.ProductVariants.IgnoreQueryFilters().CountAsync(v => v.TenantId == tid));

        // Two barcodes
        var barcodeCount = await db.ProductVariantBarcodes.IgnoreQueryFilters()
            .CountAsync(b => b.TenantId == tid);
        Assert.Equal(2, barcodeCount);

        // Stock: diagnostic counts first (helps future failures)
        var stockCount = await db.InventoryStocks.IgnoreQueryFilters().CountAsync(s => s.TenantId == tid);
        var ledgerCount = await db.InventoryLedger.IgnoreQueryFilters()
            .CountAsync(l => l.TenantId == tid && l.MovementType == MovementType.StockEntry);
        Assert.True(stockCount == 1,
            $"Expected 1 stock row, found {stockCount}. Ledger rows found: {ledgerCount}.");
        Assert.True(ledgerCount == 1,
            $"Expected 1 ledger row, found {ledgerCount}. Stock rows found: {stockCount}.");

        // Only SKU-A had stock_quantity = 5
        var skuAId = await db.ProductVariants.IgnoreQueryFilters()
            .Where(v => v.TenantId == tid && v.Sku == ("SKU-A-" + suffix).ToUpperInvariant())            .Select(v => v.Id)
            .SingleAsync();

        var stockA = await db.InventoryStocks.IgnoreQueryFilters()
            .Where(s => s.TenantId == tid && s.ProductVariantId == skuAId)
            .SingleOrDefaultAsync();
        Assert.NotNull(stockA);
        Assert.Equal(5m, stockA!.QuantityOnHand);

        // Ledger entry for SKU-A
        var ledgerA = await db.InventoryLedger.IgnoreQueryFilters()
            .Where(l => l.TenantId == tid && l.MovementType == MovementType.StockEntry)
            .ToListAsync();
        Assert.Single(ledgerA);
        Assert.Equal(0m, ledgerA[0].QuantityBefore);
        Assert.Equal(5m, ledgerA[0].QuantityChange);
        Assert.Equal(5m, ledgerA[0].QuantityAfter);
        Assert.Equal(batchId, ledgerA[0].ReferenceId);

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Commit_SameBatchTwice_SecondCommitIsIdempotentNoOp()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedCategoryAndBrand(db, tid, suffix);
        var catName = "Cat-" + suffix;

        var rows = new List<ImportRowInput>
        {
            MakeRow(1, "SKU-X-" + suffix, catName)
        };

        var (preview, batchId, hash) = await RunPreview(db, tid, suffix, rows);

        var user = new TestUserContext();

        // First commit — imports
        var h1 = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);
        var r1 = await h1.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = hash, Rows = rows },
            CancellationToken.None);
        Assert.True(r1.IsSuccess);
        Assert.Equal(1, r1.Data!.ImportedRows);

        // Second commit of same batch — all rows already imported
        var h2 = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);
        var r2 = await h2.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = hash, Rows = rows },
            CancellationToken.None);
        Assert.True(r2.IsSuccess);
        Assert.Equal(0, r2.Data!.ImportedRows);
        Assert.Equal(1, r2.Data.AlreadyImportedRows);

        // Still exactly one product variant
        Assert.Equal(1, await db.ProductVariants.IgnoreQueryFilters().CountAsync(v => v.TenantId == tid));

        await tx.RollbackAsync();
    }

    [PostgreSqlC1Fact]
    public async Task Commit_WrongHashButValidRows_StillImports_NaturalKeyIdempotencyIsTheGuard()
    {
        // C3 DEF-C3-03: The handler deliberately does NOT enforce the batch hash,
        // because doing so broke the legitimate "re-commit after network timeout"
        // case. Safety comes from natural-key idempotency (SKU), not from the hash.
        // This test documents that intended behaviour.
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedCategoryAndBrand(db, tid, suffix);
        var catName = "Cat-" + suffix;

        var rows = new List<ImportRowInput>
        {
            MakeRow(1, "SKU-Z-" + suffix, catName)
        };

        var (preview, batchId, hash) = await RunPreview(db, tid, suffix, rows);

        var user = new TestUserContext();
        var handler = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);

        // Deliberately wrong hash — the natural-key path still succeeds.
        var result = await handler.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = "WRONGHASH", Rows = rows },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Data!.ImportedRows);
        Assert.Equal(1, await db.ProductVariants.IgnoreQueryFilters().CountAsync(v => v.TenantId == tid));

        await tx.RollbackAsync();
    }

    // -- C3 DEF-C3-04: identical re-import is a safe no-op --------------------
    [PostgreSqlC1Fact]
    public async Task Commit_IdenticalReImport_ReportsAlreadyImported_NoConflict()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedCategoryAndBrand(db, tid, suffix);
        var catName = "Cat-" + suffix;

        var rows = new List<ImportRowInput>
        {
            MakeRow(1, "SKU-IDEM-" + suffix, catName, "BAR-IDEM-" + suffix, 5m)
        };

        var (preview, batchId, hash) = await RunPreview(db, tid, suffix, rows);

        var user = new TestUserContext();
        var h1 = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);
        var r1 = await h1.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = hash, Rows = rows },
            CancellationToken.None);
        Assert.True(r1.IsSuccess);
        Assert.Equal(1, r1.Data!.ImportedRows);
        Assert.Equal(0, r1.Data.ConflictRows);

        // Re-commit the *identical* rows. Per DEF-C3-04 this must be a safe
        // no-op: AlreadyImported, no Conflict, no Notes on the row.
        var h2 = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);
        var r2 = await h2.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = hash, Rows = rows },
            CancellationToken.None);

        Assert.True(r2.IsSuccess);
        Assert.Equal(0, r2.Data!.ImportedRows);
        Assert.Equal(1, r2.Data.AlreadyImportedRows);
        Assert.Equal(0, r2.Data.ConflictRows);

        var row2 = r2.Data.Rows.Single();
        Assert.Equal(ImportCommitOutcome.AlreadyImported, row2.Outcome);
        Assert.Empty(row2.Notes);

        // No duplicate variant, no duplicate stock
        Assert.Equal(1, await db.ProductVariants.IgnoreQueryFilters().CountAsync(v => v.TenantId == tid));
        Assert.Equal(1, await db.InventoryStocks.IgnoreQueryFilters().CountAsync(s => s.TenantId == tid));

        await tx.RollbackAsync();
    }

    // -- C3 DEF-C3-04: changed values produce a Conflict, not a silent skip ---
    [PostgreSqlC1Fact]
    public async Task Commit_ChangedSellingPrice_ReportsConflict_DoesNotOverwrite()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedCategoryAndBrand(db, tid, suffix);
        var catName = "Cat-" + suffix;

        var rows = new List<ImportRowInput>
        {
            MakeRow(1, "SKU-CHG-" + suffix, catName, "BAR-CHG-" + suffix, 5m)
        };

        var (preview, batchId, hash) = await RunPreview(db, tid, suffix, rows);

        var user = new TestUserContext();
        var h1 = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);
        var r1 = await h1.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = hash, Rows = rows },
            CancellationToken.None);
        Assert.True(r1.IsSuccess);
        Assert.Equal(1, r1.Data!.ImportedRows);

        // Mutate ONLY selling_price on the row — everything else identical.
        var mutatedRows = new List<ImportRowInput>
        {
            MakeRow(1, "SKU-CHG-" + suffix, catName, "BAR-CHG-" + suffix, 5m)
        };
        mutatedRows[0].SellingPrice = 999m;

        var h2 = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);
        var r2 = await h2.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = hash, Rows = mutatedRows },
            CancellationToken.None);

        Assert.True(r2.IsSuccess);
        Assert.Equal(0, r2.Data!.ImportedRows);
        Assert.Equal(0, r2.Data.AlreadyImportedRows);
        Assert.Equal(1, r2.Data.ConflictRows);

        var row2 = r2.Data.Rows.Single();
        Assert.Equal(ImportCommitOutcome.Conflict, row2.Outcome);
        Assert.Contains("selling_price", row2.Notes);
        // We changed exactly one field — the notes list should be exactly that.
        Assert.Single(row2.Notes);

        // Critically: the existing variant must NOT have been overwritten.
        var storedPrice = await db.ProductVariants.IgnoreQueryFilters()
            .Where(v => v.TenantId == tid && v.Sku == ("SKU-CHG-" + suffix).ToUpperInvariant())
            .Select(v => v.SellingPrice)
            .SingleAsync();
        Assert.Equal(150m, storedPrice);

        // Stock still exactly as the first import left it (re-import ignores
        // stock_quantity for existing variants — ledger is the source of truth).
        var stock = await db.InventoryStocks.IgnoreQueryFilters()
            .SingleAsync(s => s.TenantId == tid);
        Assert.Equal(5m, stock.QuantityOnHand);

        await tx.RollbackAsync();
    }

    // -- C3 MRP: changed mrp reports a Conflict and does not overwrite ---
    [PostgreSqlC1Fact]
    public async Task Commit_ChangedMrp_ReportsConflict_DoesNotOverwrite()
    {
        var (cs, suffix) = GetConfig();
        var tid = Guid.NewGuid();
        await using var db = NewDb(cs, tid, suffix);
        await using var tx = await db.Database.BeginTransactionAsync();

        await SeedCategoryAndBrand(db, tid, suffix);
        var catName = "Cat-" + suffix;

        // Initial import WITH mrp = 500
        var rows = new List<ImportRowInput>
        {
            MakeRow(1, "SKU-MRP-" + suffix, catName, "BAR-MRP-" + suffix, 5m)
        };
        rows[0].Mrp = 500m;

        var (preview, batchId, hash) = await RunPreview(db, tid, suffix, rows);
        var user = new TestUserContext();
        var h1 = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);
        var r1 = await h1.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = hash, Rows = rows },
            CancellationToken.None);
        Assert.True(r1.IsSuccess);
        Assert.Equal(1, r1.Data!.ImportedRows);

        // Re-import with mrp = 999
        var mutatedRows = new List<ImportRowInput>
        {
            MakeRow(1, "SKU-MRP-" + suffix, catName, "BAR-MRP-" + suffix, 5m)
        };
        mutatedRows[0].Mrp = 999m;

        var h2 = new ImportCommit_Handler(db, NewTenant(tid, suffix), user);
        var r2 = await h2.Handle(
            new ImportCommit_Command { PreviewBatchId = batchId, BatchHash = hash, Rows = mutatedRows },
            CancellationToken.None);

        Assert.True(r2.IsSuccess);
        Assert.Equal(0, r2.Data!.ImportedRows);
        Assert.Equal(1, r2.Data.ConflictRows);

        var row2 = r2.Data.Rows.Single();
        Assert.Equal(ImportCommitOutcome.Conflict, row2.Outcome);
        Assert.Contains("mrp", row2.Notes);
        Assert.Single(row2.Notes);

        // The stored Mrp must NOT have been overwritten.
        var storedMrp = await db.ProductVariants.IgnoreQueryFilters()
            .Where(v => v.TenantId == tid && v.Sku == ("SKU-MRP-" + suffix).ToUpperInvariant())
            .Select(v => v.Mrp)
            .SingleAsync();
        Assert.Equal(500m, storedMrp);

        await tx.RollbackAsync();
    }
}
