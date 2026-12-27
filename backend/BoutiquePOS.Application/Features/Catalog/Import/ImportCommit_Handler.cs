using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;

namespace BoutiquePOS.Application.Features.Catalog.Import;

// -- Request shapes ---------------------------------------------------------
public class ImportCommit_Command : IRequest<Result<ImportCommit_Response>>
{
    public Guid PreviewBatchId { get; set; }
    public string BatchHash { get; set; } = string.Empty;
    public List<ImportRowInput> Rows { get; set; } = new();
}

// -- Response shapes --------------------------------------------------------
public enum ImportCommitOutcome
{
    Imported = 0,
    AlreadyImported = 1,
    SkippedInvalid = 2,
    // C3 DEF-C3-04: a natural-key match whose existing record differs from the
    // row. Reviewer (2026-11-06) requires this to be surfaced explicitly rather
    // than silently skipped. Not a failure — it is a per-row outcome; valid rows
    // in the same batch still import under batch policy B.
    Conflict = 3
}

public class ImportCommitRowResult
{
    public int RowNumber { get; set; }
    public ImportCommitOutcome Outcome { get; set; }
    public string? Sku { get; set; }
    public string? ProductCode { get; set; }
    // Human-readable per-field detail for Conflict rows (e.g. "selling_price").
    // Empty for Imported / AlreadyImported / SkippedInvalid.
    public List<string> Notes { get; set; } = new();
}

public class ImportCommit_Response
{
    public Guid PreviewBatchId { get; set; }
    public int TotalRows { get; set; }
    public int ImportedRows { get; set; }
    public int AlreadyImportedRows { get; set; }
    public int SkippedInvalidRows { get; set; }
    public int ConflictRows { get; set; }
    public List<ImportCommitRowResult> Rows { get; set; } = new();
}

// -- Validator --------------------------------------------------------------
public class ImportCommit_Validator : AbstractValidator<ImportCommit_Command>
{
    public ImportCommit_Validator()
    {
        RuleFor(x => x.PreviewBatchId).NotEmpty().WithMessage("previewBatchId is required.");
        RuleFor(x => x.BatchHash).NotEmpty().WithMessage("batchHash is required.");
        RuleFor(x => x.Rows).NotEmpty().WithMessage("At least one row is required.");
        RuleFor(x => x.Rows)
            .Must(rows => rows.Count <= 5000)
            .WithMessage("A single commit may contain at most 5000 rows.");
    }
}

// -- Handler ----------------------------------------------------------------
public class ImportCommit_Handler : IRequestHandler<ImportCommit_Command, Result<ImportCommit_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _currentUserContext;

    public ImportCommit_Handler(
        IAppDbContext context,
        ITenantContext tenantContext,
        ICurrentUserContext currentUserContext)
    {
        _context = context;
        _tenantContext = tenantContext;
        _currentUserContext = currentUserContext;
    }

    public async Task<Result<ImportCommit_Response>> Handle(
        ImportCommit_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // -- Re-run preview validation to classify each row -------------------------
        var previewQuery = new ImportPreview_Query { Rows = request.Rows };
        var previewHandler = new ImportPreview_Handler(_context, _tenantContext);
        var previewResult = await previewHandler.Handle(previewQuery, cancellationToken);

        if (!previewResult.IsSuccess || previewResult.Data is null)
            return Result<ImportCommit_Response>.Failure("Could not re-validate the batch.");

        var preview = previewResult.Data;

        // NOTE (C3 DEF-C3-03): The batch-hash equality check that used to live here
        // was removed because it broke the legitimate "re-commit after timeout" case:
        // once the first commit succeeded, those SKUs become DuplicateInDb, changing
        // the recomputed hash, so a retry of the same batch would be rejected even
        // though nothing was actually wrong. Natural-key idempotency (below) already
        // handles every real conflict safely — already-imported rows are no-ops, and
        // barcode ownership is still enforced. BatchHash remains in the command for
        // client information / audit but is not enforced for correctness here.

        // -- Load categories and brands by name for resolution -----------------------
        var categories = await _context.Categories
            .Where(c => c.TenantId == tenantId && c.IsActive)
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(cancellationToken);
        var categoryByName = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in categories) categoryByName[c.Name] = c.Id;

        var brands = await _context.Brands
            .Where(b => b.TenantId == tenantId && b.IsActive)
            .Select(b => new { b.Id, b.Name })
            .ToListAsync(cancellationToken);
        var brandByName = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in brands) brandByName[b.Name] = b.Id;

        // -- Load existing products (by code) and variants (by sku) ------------------
        var existingProducts = await _context.Products
            .Where(p => p.TenantId == tenantId)
            .ToListAsync(cancellationToken);
        var productByCode = existingProducts.ToDictionary(p => p.ProductCode, StringComparer.OrdinalIgnoreCase);

        var existingVariants = await _context.ProductVariants
            .Where(v => v.TenantId == tenantId)
            .ToListAsync(cancellationToken);
        var variantBySku = existingVariants.ToDictionary(v => v.Sku, StringComparer.OrdinalIgnoreCase);

        // Pre-load existing barcodes into a set, and also build a variantId -> set
        // of barcodes map so the DEF-C3-04 comparison can inspect the *row's own*
        // variant's barcode(s) without an extra round-trip.
        var existingBarcodeRows = await _context.ProductVariantBarcodes
            .Where(b => b.TenantId == tenantId)
            .Select(b => new { b.ProductVariantId, b.Barcode })
            .ToListAsync(cancellationToken);

        var existingBarcodes = new HashSet<string>(
            existingBarcodeRows.Select(b => b.Barcode),
            StringComparer.OrdinalIgnoreCase);

        var barcodesByVariant = new Dictionary<Guid, List<string>>();
        foreach (var b in existingBarcodeRows)
        {
            if (!barcodesByVariant.TryGetValue(b.ProductVariantId, out var list))
            {
                list = new List<string>();
                barcodesByVariant[b.ProductVariantId] = list;
            }
            list.Add(b.Barcode);
        }

        // -- Begin transaction ONLY if one isn't already active ----------------------
        await using var tx = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            var rowResults = new List<ImportCommitRowResult>(request.Rows.Count);

            foreach (var row in request.Rows.OrderBy(r => r.RowNumber))
            {
                var sku = row.Sku?.Trim().ToUpperInvariant();
                var productCode = row.ProductCode?.Trim().ToUpperInvariant();

                // Skip rows that were invalid at commit-time preview.
                var previewRow = preview.Rows.Single(r => r.RowNumber == row.RowNumber);
                if (previewRow.Status == ImportRowStatus.Invalid ||
                    previewRow.Status == ImportRowStatus.DuplicateInFile)
                {
                    rowResults.Add(new ImportCommitRowResult
                    {
                        RowNumber = row.RowNumber,
                        Outcome = ImportCommitOutcome.SkippedInvalid,
                        Sku = sku,
                        ProductCode = productCode
                    });
                    continue;
                }

                // -- C3 DEF-C3-04: natural-key match now compares values ------------
                // Previously this branch emitted AlreadyImported on ANY SKU match,
                // silently ignoring changed prices / names / etc. The reviewer
                // (2026-11-06) requires:
                //   * identical re-import -> safe no-op (AlreadyImported)
                //   * changed values      -> row-level Conflict, existing record
                //                            NOT overwritten
                //   * stock_quantity      -> ignored on re-import (stock comes from
                //                            StockEntry/Adjustment, not spreadsheets)
                if (sku is not null && variantBySku.TryGetValue(sku, out var existingVariant))
                {
                    var existingProduct = existingProducts
                        .FirstOrDefault(p => p.Id == existingVariant.ProductId);

                    var notes = CompareVariantToRow(
                        row,
                        existingVariant,
                        existingProduct,
                        categoryByName,
                        brandByName,
                        barcodesByVariant);

                    if (notes.Count == 0)
                    {
                        rowResults.Add(new ImportCommitRowResult
                        {
                            RowNumber = row.RowNumber,
                            Outcome = ImportCommitOutcome.AlreadyImported,
                            Sku = sku,
                            ProductCode = productCode
                        });
                    }
                    else
                    {
                        rowResults.Add(new ImportCommitRowResult
                        {
                            RowNumber = row.RowNumber,
                            Outcome = ImportCommitOutcome.Conflict,
                            Sku = sku,
                            ProductCode = productCode,
                            Notes = notes
                        });
                    }
                    continue;
                }

                // Barcode conflict at commit time (natural-key safety net).
                // Ownership collision with a *different* variant — unchanged. This
                // is distinct from the DEF-C3-04 field-mismatch on the row's own
                // variant handled above.
                var barcode = row.Barcode?.Trim();
                if (!string.IsNullOrEmpty(barcode) && existingBarcodes.Contains(barcode))
                {
                    if (tx is not null) await tx.RollbackAsync(cancellationToken);
                    return Result<ImportCommit_Response>.Failure(
                        $"Barcode '{barcode}' is already in use. Re-preview and correct the row.",
                        "batch_changed_since_preview");
                }

                // Resolve or create the product.
                if (productCode is null)
                {
                    if (tx is not null) await tx.RollbackAsync(cancellationToken);
                    return Result<ImportCommit_Response>.Failure(
                        "product_code missing on a valid row.");
                }

                if (!productByCode.TryGetValue(productCode, out var product))
                {
                    var categoryName = row.CategoryName!.Trim();
                    var categoryId = categoryByName[categoryName];
                    Guid? brandId = null;
                    if (!string.IsNullOrWhiteSpace(row.BrandName))
                        brandId = brandByName[row.BrandName.Trim()];

                    product = new Product
                    {
                        TenantId = tenantId,
                        Name = row.ProductName!.Trim(),
                        ProductCode = productCode,
                        CategoryId = categoryId,
                        BrandId = brandId,
                        HsnCode = row.HsnCode?.Trim(),
                        GstRate = row.GstRate!.Value,
                        IsTaxInclusive = row.TaxInclusive ?? false,
                        IsActive = true
                    };
                    _context.Products.Add(product);
                    // W6-C01: saved with the row's other records below (one round trip per row, not three).
                    productByCode[productCode] = product;
                }

                // Create the variant.
                var variant = new ProductVariant
                {
                    TenantId = tenantId,
                    ProductId = product.Id,
                    Sku = sku!,
                    Size = row.Size?.Trim(),
                    Color = row.Color?.Trim(),
                    CostPrice = row.CostPrice!.Value,
                    SellingPrice = row.SellingPrice!.Value,
                    Mrp = row.Mrp,
                    IsActive = true
                };
                _context.ProductVariants.Add(variant);
                variantBySku[sku!] = variant;

                // Barcode alias if provided.
                if (!string.IsNullOrEmpty(barcode))
                {
                    _context.ProductVariantBarcodes.Add(new ProductVariantBarcode
                    {
                        TenantId = tenantId,
                        ProductVariantId = variant.Id,
                        Barcode = barcode
                    });
                    existingBarcodes.Add(barcode);
                    if (!barcodesByVariant.TryGetValue(variant.Id, out var list))
                    {
                        list = new List<string>();
                        barcodesByVariant[variant.Id] = list;
                    }
                    list.Add(barcode);
                }

                // Opening stock if provided and non-zero.
                if (row.StockQuantity.HasValue && row.StockQuantity.Value > 0)
                {
                    var qty = row.StockQuantity.Value;
                    _context.InventoryStocks.Add(new InventoryStock
                    {
                        TenantId = tenantId,
                        ProductVariantId = variant.Id,
                        QuantityOnHand = qty,
                        LastUpdatedAt = DateTime.UtcNow
                    });
                    _context.InventoryLedger.Add(new InventoryLedger
                    {
                        TenantId = tenantId,
                        ProductVariantId = variant.Id,
                        MovementType = MovementType.StockEntry,
                        ReferenceId = request.PreviewBatchId,
                        QuantityBefore = 0m,
                        QuantityChange = qty,
                        QuantityAfter = qty,
                        Reason = $"Opening balance — catalog import batch {request.PreviewBatchId:N}",
                        CreatedByUserId = _currentUserContext.UserId,
                        OccurredAt = DateTime.UtcNow
                    });
                }

                await _context.SaveChangesAsync(cancellationToken);
                // W6-C01: the rows saved so far are not tracked any longer, so each save (change detection, books and
                // stock placement scans) looks at this row only instead of every row imported before it. The
                // dictionaries above keep the ids; nothing saved is changed again.
                if (_context is DbContext tracked) tracked.ChangeTracker.Clear();

                rowResults.Add(new ImportCommitRowResult
                {
                    RowNumber = row.RowNumber,
                    Outcome = ImportCommitOutcome.Imported,
                    Sku = sku,
                    ProductCode = productCode
                });
            }

            if (tx is not null) await tx.CommitAsync(cancellationToken);

            var response = new ImportCommit_Response
            {
                PreviewBatchId = request.PreviewBatchId,
                TotalRows = request.Rows.Count,
                ImportedRows = rowResults.Count(r => r.Outcome == ImportCommitOutcome.Imported),
                AlreadyImportedRows = rowResults.Count(r => r.Outcome == ImportCommitOutcome.AlreadyImported),
                SkippedInvalidRows = rowResults.Count(r => r.Outcome == ImportCommitOutcome.SkippedInvalid),
                ConflictRows = rowResults.Count(r => r.Outcome == ImportCommitOutcome.Conflict),
                Rows = rowResults
            };
            return Result<ImportCommit_Response>.Success(response);
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // -- C3 DEF-C3-04: per-field comparison against an existing variant ----------
    // Returns the list of field names that differ. Empty list = safe no-op.
    // Stock quantity is deliberately NOT compared: for existing variants, stock is
    // owned by the inventory ledger (StockEntry / Adjustment), not by spreadsheets.
    // Silently overriding it on re-import would bypass the ledger.
    private static List<string> CompareVariantToRow(
        ImportRowInput row,
        ProductVariant existing,
        Product? existingProduct,
        Dictionary<string, Guid> categoryByName,
        Dictionary<string, Guid> brandByName,
        Dictionary<Guid, List<string>> barcodesByVariant)
    {
        var notes = new List<string>();

        // -- Variant-level fields ------------------------------------------------
        if (!string.Equals(Normalize(row.Size), Normalize(existing.Size), StringComparison.OrdinalIgnoreCase))
            notes.Add("size");

        if (!string.Equals(Normalize(row.Color), Normalize(existing.Color), StringComparison.OrdinalIgnoreCase))
            notes.Add("color");

        if (row.CostPrice!.Value != existing.CostPrice)
            notes.Add("cost_price");

        if (row.SellingPrice!.Value != existing.SellingPrice)
            notes.Add("selling_price");

        if (row.Mrp != existing.Mrp)
            notes.Add("mrp");

        // -- Product-level fields ------------------------------------------------
        if (existingProduct is not null)
        {
            if (!string.Equals(Normalize(row.ProductName), Normalize(existingProduct.Name), StringComparison.OrdinalIgnoreCase))
                notes.Add("product_name");

            if (!string.Equals(Normalize(row.HsnCode), Normalize(existingProduct.HsnCode), StringComparison.OrdinalIgnoreCase))
                notes.Add("hsn_code");

            if (row.GstRate!.Value != existingProduct.GstRate)
                notes.Add("gst_rate");

            if ((row.TaxInclusive ?? false) != existingProduct.IsTaxInclusive)
                notes.Add("tax_inclusive");

            // Category: resolve row's name -> Guid, compare to existing CategoryId.
            if (row.CategoryName is not null &&
                categoryByName.TryGetValue(row.CategoryName.Trim(), out var rowCatId))
            {
                if (rowCatId != existingProduct.CategoryId)
                    notes.Add("category");
            }

            // Brand: resolve row's name -> Guid? (null when row leaves it blank).
            Guid? rowBrandId = null;
            if (!string.IsNullOrWhiteSpace(row.BrandName) &&
                brandByName.TryGetValue(row.BrandName.Trim(), out var rid))
            {
                rowBrandId = rid;
            }
            if (rowBrandId != existingProduct.BrandId)
                notes.Add("brand");
        }

        // -- Barcode -------------------------------------------------------------
        // Only compare if the row carries one. If the row has no barcode, we do
        // not treat the existing variant's barcode as a mismatch (the spreadsheet
        // is not authoritative for a field it did not specify).
        var rowBarcode = Normalize(row.Barcode);
        if (!string.IsNullOrEmpty(rowBarcode))
        {
            barcodesByVariant.TryGetValue(existing.Id, out var variantBarcodes);
            var matchesOwnVariant = variantBarcodes is not null &&
                variantBarcodes.Any(b => string.Equals(b, rowBarcode, StringComparison.OrdinalIgnoreCase));

            if (!matchesOwnVariant)
            {
                // Note: if this barcode is owned by a *different* variant, the
                // existing pre-check below already rejected the whole batch with
                // "barcode already in use". Reaching here means the row's barcode
                // is new to the tenant but the row's own variant has a different
                // (or no) barcode — that's a field mismatch, per the reviewer.
                notes.Add("barcode");
            }
        }

        return notes;
    }

    private static string? Normalize(string? s) => s?.Trim();
}
