using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Products;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BoutiquePOS.Application.Features.Catalog.Import;

// -- Request shapes ---------------------------------------------------------
public class ImportRowInput
{
    public int RowNumber { get; set; }
    public string? ProductCode { get; set; }
    public string? ProductName { get; set; }
    public string? CategoryName { get; set; }
    public string? BrandName { get; set; }
    public string? HsnCode { get; set; }
    public decimal? GstRate { get; set; }
    public bool? TaxInclusive { get; set; }
    public string? Sku { get; set; }
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal? CostPrice { get; set; }
    public decimal? SellingPrice { get; set; }
    // C3 MRP: nullable, no constraint on relation to selling price (DEC-15).
    public decimal? Mrp { get; set; }
    public string? Barcode { get; set; }
    public decimal? StockQuantity { get; set; }
}

public class ImportPreview_Query : IRequest<Result<ImportPreview_Response>>
{
    public List<ImportRowInput> Rows { get; set; } = new();
}

// -- Response shapes --------------------------------------------------------
public enum ImportRowStatus
{
    Valid = 0,
    Invalid = 1,
    DuplicateInFile = 2,
    DuplicateInDb = 3
}

public class ImportRowResult
{
    public int RowNumber { get; set; }
    public ImportRowStatus Status { get; set; }
    public List<string> Errors { get; set; } = new();
    // For DuplicateInDb rows that exactly match an already-imported row, this is true:
    // a re-commit will treat it as an idempotent no-op rather than a conflict.
    public bool AlreadyImported { get; set; }
}

public class ImportPreview_Response
{
    public Guid PreviewBatchId { get; set; }
    public string BatchHash { get; set; } = string.Empty;
    public int TotalRows { get; set; }
    public int ValidRows { get; set; }
    public int AlreadyImportedRows { get; set; }
    public int InvalidRows { get; set; }
    public int DuplicateInFileRows { get; set; }
    public int DuplicateInDbRows { get; set; }
    public List<ImportRowResult> Rows { get; set; } = new();
}

// -- Validator --------------------------------------------------------------
public class ImportPreview_Validator : AbstractValidator<ImportPreview_Query>
{
    public ImportPreview_Validator()
    {
        RuleFor(x => x.Rows).NotEmpty().WithMessage("At least one row is required.");
        RuleFor(x => x.Rows)
            .Must(rows => rows.Count <= 5000)
            .WithMessage("A single preview may contain at most 5000 rows.");
    }
}

// -- Handler ----------------------------------------------------------------
public class ImportPreview_Handler : IRequestHandler<ImportPreview_Query, Result<ImportPreview_Response>>
{
    private static readonly System.Text.RegularExpressions.Regex SkuPattern =
        new("^[a-zA-Z0-9\\-_]+$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public ImportPreview_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<ImportPreview_Response>> Handle(
        ImportPreview_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // Pre-load active categories and brands by name (case-insensitive) for resolution.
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
                var brandRequired = await BrandRule.IsRequiredAsync(_context, tenantId, cancellationToken); // W1 slice 5c

        // Pre-load existing SKUs and barcodes for DB-duplicate detection.
        var existingSkus = new HashSet<string>(
            await _context.ProductVariants
                .Where(v => v.TenantId == tenantId)
                .Select(v => v.Sku)
                .ToListAsync(cancellationToken),
            StringComparer.OrdinalIgnoreCase);

        var existingBarcodes = new HashSet<string>(
            await _context.ProductVariantBarcodes
                .Where(b => b.TenantId == tenantId)
                .Select(b => b.Barcode)
                .ToListAsync(cancellationToken),
            StringComparer.OrdinalIgnoreCase);

        // Track intra-file duplicates.
        var seenSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenBarcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var results = new List<ImportRowResult>(request.Rows.Count);
        var validRows = new List<ImportRowInput>();

        foreach (var row in request.Rows)
        {
            var result = new ImportRowResult { RowNumber = row.RowNumber };

            void Err(string msg) => result.Errors.Add(msg);

            var productCode = row.ProductCode?.Trim().ToUpperInvariant();
            var productName = row.ProductName?.Trim();
            var categoryName = row.CategoryName?.Trim();
            var brandName = row.BrandName?.Trim();
            var hsnCode = row.HsnCode?.Trim();
            var sku = row.Sku?.Trim().ToUpperInvariant();
            var size = row.Size?.Trim();
            var color = row.Color?.Trim();
            var barcode = row.Barcode?.Trim();

            // -- Required fields ------------------------------------------------------
            if (string.IsNullOrWhiteSpace(productCode)) Err("product_code is required.");
            else if (productCode.Length > 50) Err("product_code must not exceed 50 characters.");

            if (string.IsNullOrWhiteSpace(productName)) Err("product_name is required.");
            else if (productName.Length > 200) Err("product_name must not exceed 200 characters.");

            if (string.IsNullOrWhiteSpace(categoryName)) Err("category is required.");
            else if (!categoryByName.ContainsKey(categoryName)) Err($"Category '{categoryName}' not found or inactive.");

                       if (string.IsNullOrWhiteSpace(brandName))
            {
                if (brandRequired) Err("brand is required.");
            }
            else if (!brandByName.ContainsKey(brandName))
                Err($"Brand '{brandName}' not found or inactive.");

            if (!string.IsNullOrWhiteSpace(hsnCode) && hsnCode.Length > 20)
                Err("hsn_code must not exceed 20 characters.");

            if (!row.GstRate.HasValue) Err("gst_rate is required.");
            else if (row.GstRate < 0 || row.GstRate > 100) Err("gst_rate must be between 0 and 100.");

            if (string.IsNullOrWhiteSpace(sku)) Err("sku is required.");
            else
            {
                if (sku.Length > 100) Err("sku must not exceed 100 characters.");
                if (!SkuPattern.IsMatch(sku)) Err("sku may only contain letters, numbers, hyphens, and underscores.");
            }

            if (!string.IsNullOrWhiteSpace(size) && size.Length > 50)
                Err("size must not exceed 50 characters.");
            if (!string.IsNullOrWhiteSpace(color) && color.Length > 50)
                Err("color must not exceed 50 characters.");

            if (!row.CostPrice.HasValue) Err("cost_price is required.");
            else if (row.CostPrice < 0) Err("cost_price must be zero or greater.");

            if (!row.SellingPrice.HasValue) Err("selling_price is required.");
            else if (row.SellingPrice < 0) Err("selling_price must be zero or greater.");

            // C3 MRP: nullable. No relation to selling price (DEC-15).
            if (row.Mrp.HasValue && row.Mrp < 0)
                Err("mrp must be zero or greater.");

            if (!string.IsNullOrWhiteSpace(barcode) && barcode.Length > 100)
                Err("barcode must not exceed 100 characters.");

            if (row.StockQuantity.HasValue && row.StockQuantity < 0)
                Err("stock_quantity must be zero or greater.");
            if (row.StockQuantity.HasValue && decimal.Round(row.StockQuantity.Value, 3) != row.StockQuantity.Value)
                Err("stock_quantity cannot have more than 3 decimal places.");

            // -- Intra-file duplicates ------------------------------------------------
            if (!string.IsNullOrWhiteSpace(sku) && !seenSkus.Add(sku))
                Err($"sku '{sku}' appears more than once in this file.");
            if (!string.IsNullOrWhiteSpace(barcode) && !seenBarcodes.Add(barcode))
                Err($"barcode '{barcode}' appears more than once in this file.");

            // -- DB duplicates (informational; may be idempotent) ---------------------
            if (!string.IsNullOrWhiteSpace(sku) && existingSkus.Contains(sku))
                result.AlreadyImported = true;
            if (!string.IsNullOrWhiteSpace(barcode) && existingBarcodes.Contains(barcode))
                result.AlreadyImported = true;

            // -- Classify -------------------------------------------------------------
            if (result.Errors.Count > 0)
            {
                var isFileDup = result.Errors.Any(e => e.Contains("appears more than once"));
                result.Status = isFileDup ? ImportRowStatus.DuplicateInFile : ImportRowStatus.Invalid;
            }
            else if (result.AlreadyImported)
            {
                result.Status = ImportRowStatus.DuplicateInDb;
            }
            else
            {
                result.Status = ImportRowStatus.Valid;
                validRows.Add(row);
            }

            results.Add(result);
        }

        // -- Batch hash over the valid rows only ------------------------------------
        var batchHash = ComputeBatchHash(validRows);
        var previewBatchId = Guid.NewGuid();

        var response = new ImportPreview_Response
        {
            PreviewBatchId = previewBatchId,
            BatchHash = batchHash,
            TotalRows = request.Rows.Count,
            ValidRows = results.Count(r => r.Status == ImportRowStatus.Valid),
            AlreadyImportedRows = results.Count(r => r.Status == ImportRowStatus.DuplicateInDb),
            InvalidRows = results.Count(r => r.Status == ImportRowStatus.Invalid),
            DuplicateInFileRows = results.Count(r => r.Status == ImportRowStatus.DuplicateInFile),
            DuplicateInDbRows = results.Count(r => r.Status == ImportRowStatus.DuplicateInDb),
            Rows = results
        };

        return Result<ImportPreview_Response>.Success(response);
    }

    private static string ComputeBatchHash(List<ImportRowInput> validRows)
    {
        static string D(decimal? v) => v.HasValue
            ? v.Value.ToString("0.############################", CultureInfo.InvariantCulture)
            : "null";

        var sb = new StringBuilder();
        foreach (var r in validRows.OrderBy(r => r.RowNumber))
        {
            sb.Append("pc=").Append(r.ProductCode?.Trim().ToUpperInvariant() ?? "").Append('|');
            sb.Append("sku=").Append(r.Sku?.Trim().ToUpperInvariant() ?? "").Append('|');
            sb.Append("cat=").Append(r.CategoryName?.Trim() ?? "").Append('|');
            sb.Append("brd=").Append(r.BrandName?.Trim() ?? "").Append('|');
            sb.Append("hsn=").Append(r.HsnCode?.Trim() ?? "").Append('|');
            sb.Append("gst=").Append(D(r.GstRate)).Append('|');
            sb.Append("ti=").Append(r.TaxInclusive.HasValue ? r.TaxInclusive.Value.ToString() : "null").Append('|');
            sb.Append("sz=").Append(r.Size?.Trim() ?? "").Append('|');
            sb.Append("cl=").Append(r.Color?.Trim() ?? "").Append('|');
            sb.Append("cp=").Append(D(r.CostPrice)).Append('|');
            sb.Append("sp=").Append(D(r.SellingPrice)).Append('|');
            sb.Append("mrp=").Append(D(r.Mrp)).Append('|');
            sb.Append("bc=").Append(r.Barcode?.Trim() ?? "").Append('|');
            sb.Append("sq=").Append(D(r.StockQuantity)).Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
