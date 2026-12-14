// C3 master export - one row per product variant, CSV, formula-injection protected.
// Columns match the import CSV (snake_case) so the exported file round-trips.
// Stock reflects current on-hand (InventoryStock.QuantityOnHand), not the ledger.

using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Catalog.Export;

// -- Query -----------------------------------------------------------------
public class ExportMasterCsv_Query : IRequest<Result<string>>
{
    // No parameters. Tenant is resolved from ITenantContext inside the handler.
    // Filtering options (isActive, categoryId, brandId) can be added later if needed.
}

// -- Handler ---------------------------------------------------------------
public class ExportMasterCsv_Handler : IRequestHandler<ExportMasterCsv_Query, Result<string>>
{
    // Column order is the contract: any change here must be mirrored in the import
    // CSV header (ImportPreview_Handler.ImportRowInput) and the frontend parser.
    private static readonly string[] Headers =
    {
        "product_code",
        "product_name",
        "category_name",
        "brand_name",
        "hsn_code",
        "gst_rate",
        "tax_inclusive",
        "sku",
        "size",
        "color",
        "cost_price",
        "selling_price",
        "mrp",
        "barcode",
        "stock_quantity"
    };

    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public ExportMasterCsv_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<string>> Handle(
        ExportMasterCsv_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // Load variants with their product, category, brand.
        // Barcodes and stock are loaded separately (one-to-many) to avoid cartesian rows.
        var variantRows = await _context.ProductVariants
            .Where(v => v.TenantId == tenantId && v.IsActive)
            .Join(_context.Products.Where(p => p.TenantId == tenantId && p.IsActive),
                v => v.ProductId, p => p.Id,
                (v, p) => new
                {
                    v.Id,
                    v.Sku,
                    v.Size,
                    v.Color,
                    v.CostPrice,
                    v.SellingPrice,
                    v.Mrp,
                    ProductCode = p.ProductCode,
                    ProductName = p.Name,
                    p.CategoryId,
                    p.BrandId,
                    p.HsnCode,
                    p.GstRate,
                    p.IsTaxInclusive
                })
            .OrderBy(r => r.ProductCode)
            .ThenBy(r => r.Sku)
            .ToListAsync(cancellationToken);

        var categoryIds = variantRows.Select(r => r.CategoryId).Distinct().ToList();
        var brandIds = variantRows.Where(r => r.BrandId.HasValue).Select(r => r.BrandId!.Value).Distinct().ToList();
        var variantIds = variantRows.Select(r => r.Id).ToList();

        var categoryNameById = await _context.Categories
            .Where(c => c.TenantId == tenantId && categoryIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

        var brandNameById = await _context.Brands
            .Where(b => b.TenantId == tenantId && brandIds.Contains(b.Id))
            .Select(b => new { b.Id, b.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

        // A variant may have 0..N barcodes; join with ";" for the single CSV cell.
        var barcodesByVariant = await _context.ProductVariantBarcodes
            .Where(b => b.TenantId == tenantId && variantIds.Contains(b.ProductVariantId))
            .Select(b => new { b.ProductVariantId, b.Barcode })
            .ToListAsync(cancellationToken)
            .ContinueWith(t => t.Result
                .GroupBy(b => b.ProductVariantId)
                .ToDictionary(g => g.Key, g => string.Join(";", g.Select(b => b.Barcode).OrderBy(x => x))),
                cancellationToken);

        var stockByVariant = await _context.InventoryStocks
            .Where(s => s.TenantId == tenantId && variantIds.Contains(s.ProductVariantId))
            .Select(s => new { s.ProductVariantId, s.QuantityOnHand })
            .ToDictionaryAsync(x => x.ProductVariantId, x => x.QuantityOnHand, cancellationToken);

        // Build the row set.
        var csvRows = new List<IEnumerable<string?>>(variantRows.Count + 1)
        {
            Headers.Cast<string?>()
        };

        foreach (var r in variantRows)
        {
            categoryNameById.TryGetValue(r.CategoryId, out var categoryName);
            string? brandName = null;
            if (r.BrandId.HasValue) brandNameById.TryGetValue(r.BrandId.Value, out brandName);
            barcodesByVariant.TryGetValue(r.Id, out var barcodeCell);
            decimal? stock = stockByVariant.TryGetValue(r.Id, out var q) ? q : null;

            csvRows.Add(new string?[]
            {
                r.ProductCode,
                r.ProductName,
                categoryName,
                brandName,
                r.HsnCode,
                FormatDecimal(r.GstRate),
                r.IsTaxInclusive ? "true" : "false",
                r.Sku,
                r.Size,
                r.Color,
                FormatDecimal(r.CostPrice),
                FormatDecimal(r.SellingPrice),
                r.Mrp.HasValue ? FormatDecimal(r.Mrp.Value) : null,
                barcodeCell,
                stock.HasValue ? FormatDecimal(stock.Value) : null
            });
        }

        var csv = CsvEscaper.EscapeCsv(csvRows);
        return Result<string>.Success(csv);
    }

    // Use invariant culture so decimal separator is always "." regardless of server locale.
    private static string FormatDecimal(decimal value)
    {
        return value.ToString("0.############################",
            System.Globalization.CultureInfo.InvariantCulture);
    }
}
