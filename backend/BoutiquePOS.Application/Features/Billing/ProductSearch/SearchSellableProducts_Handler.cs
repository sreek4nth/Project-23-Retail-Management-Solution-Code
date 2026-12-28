using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Billing.ProductSearch;

/// <summary>
/// Searches active, sellable product variants for the POS billing screen.
/// Read-only - does not touch Sale/Invoice/Inventory tables.
/// Reuses Phase 1 (Product, ProductVariant) and Phase 2 (InventoryStock) entities as-is.
/// </summary>
public class SearchSellableProducts_Query : IRequest<Result<List<SearchSellableProducts_Response>>>
{
    /// <summary>Matches against Product.Name, Product.ProductCode, and ProductVariant.Sku.</summary>
    public string? SearchTerm { get; set; }
    public Guid? CategoryId { get; set; }

    /// <summary>
    /// W2 slice 1 (GAP-W0-001): scanner lookup. When true, only an item whose barcode or SKU equals the
    /// term exactly (ignoring case and surrounding spaces) is returned; partial matches never are.
    /// </summary>
    public bool ExactCode { get; set; }
}

public class SearchSellableProducts_Response
{
    public Guid ProductVariantId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public decimal SellingPrice { get; set; }
    public decimal GstRate { get; set; }
    public decimal QuantityAvailable { get; set; }
    public bool IsTaxInclusive { get; set; }

    // W7-4 (GAP-W7-003): set when the code is exactly a barcode that sells in one of the item's units (the BOX
    // barcode of a pack of 12 PCS): one scan adds 1 of that unit. Null = 1 base unit, as before.
    public Guid? ScannedUnitId { get; set; }
    public string? ScannedUnitCode { get; set; }
    public decimal? ScannedUnitFactor { get; set; }
}

public class SearchSellableProducts_Handler
    : IRequestHandler<SearchSellableProducts_Query, Result<List<SearchSellableProducts_Response>>>
{
        /// <summary>W1 slice 5a: a search never returns more rows than this (GAP-W0-002).</summary>
    public const int MaxResults = 50;

    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public SearchSellableProducts_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<List<SearchSellableProducts_Response>>> Handle(
        SearchSellableProducts_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var query = _context.ProductVariants
            .Include(v => v.Product)
                .ThenInclude(p => p.Category)
            .Include(v => v.InventoryStock)
            .Include(v => v.Barcodes)
            .Where(v => v.TenantId == tenantId
                        && v.IsActive
                        && v.Product.IsActive);

        if (request.CategoryId.HasValue)
            query = query.Where(v => v.Product.CategoryId == request.CategoryId.Value);

 var ordered = query.OrderBy(v => v.Product.Name);

        if (request.ExactCode)
        {
            // Scanner path: no partial matches. An empty code finds nothing.
            if (string.IsNullOrWhiteSpace(request.SearchTerm))
                return Result<List<SearchSellableProducts_Response>>.Success(new List<SearchSellableProducts_Response>());
            var code = request.SearchTerm.Trim().ToLower();
            query = query.Where(v => v.Barcodes.Any(b => b.Barcode.ToLower() == code) || v.Sku.ToLower() == code);
            ordered = query.OrderBy(v => v.Product.Name);
        }
        else if (!string.IsNullOrWhiteSpace(request.SearchTerm))
        {
            var term = request.SearchTerm.Trim().ToLower();
            query = query.Where(v =>
                v.Product.Name.ToLower().Contains(term) ||
                v.Product.ProductCode.ToLower().Contains(term) ||
                v.Sku.ToLower().Contains(term) ||
                               v.Barcodes.Any(b => b.Barcode.ToLower().Contains(term)));

            // Exact barcode, SKU or code comes first, so the limit can never cut off the exact item.
            ordered = query
                .OrderBy(v => v.Barcodes.Any(b => b.Barcode.ToLower() == term) ? 0
                    : v.Sku.ToLower() == term ? 1
                    : v.Product.ProductCode.ToLower() == term ? 2
                    : 3)
                .ThenBy(v => v.Product.Name);
        }

        var results = await ordered
            .ThenBy(v => v.Sku)
            .Take(MaxResults)
            
            .Select(v => new SearchSellableProducts_Response
            {
                ProductVariantId = v.Id,
                ProductId = v.ProductId,
                ProductName = v.Product.Name,
                ProductCode = v.Product.ProductCode,
                Sku = v.Sku,
                Size = v.Size,
                Color = v.Color,
                CategoryName = v.Product.Category.Name,
                SellingPrice = v.SellingPrice,
                GstRate = v.Product.GstRate,
                QuantityAvailable = v.InventoryStock != null ? v.InventoryStock.QuantityOnHand : 0,
                IsTaxInclusive = v.Product.IsTaxInclusive
            })
            .ToListAsync(cancellationToken);

        // W7-4 (GAP-W7-003): the unit of a barcode that is exactly the code. A unit barcode whose unit is no longer
        // an active unit of the item never adds the item in another unit: it is left out (the cashier looks the item
        // up), unless the code is also the item's SKU.
        if (!string.IsNullOrWhiteSpace(request.SearchTerm) && results.Count > 0)
        {
            var exact = request.SearchTerm.Trim().ToLower();
            var ids = results.Select(r => r.ProductVariantId).ToList();
            var unitHits = await _context.ProductVariantBarcodes.AsNoTracking()
                .Where(b => b.TenantId == tenantId && ids.Contains(b.ProductVariantId) && b.UnitOfMeasureId != null && b.Barcode.ToLower() == exact)
                .Select(b => new
                {
                    b.ProductVariantId,
                    UnitId = b.UnitOfMeasureId!.Value,
                    b.UnitOfMeasure!.Code,
                    b.UnitOfMeasure.IsActive,
                    Factor = _context.ProductVariantUnits
                        .Where(u => u.TenantId == tenantId && u.ProductVariantId == b.ProductVariantId && u.UnitOfMeasureId == b.UnitOfMeasureId && !u.IsBase)
                        .Select(u => (decimal?)u.Factor).FirstOrDefault(),
                })
                .ToListAsync(cancellationToken);
            foreach (var hit in unitHits)
            {
                var row = results.First(r => r.ProductVariantId == hit.ProductVariantId);
                if (hit.IsActive && hit.Factor is > 0m)
                {
                    row.ScannedUnitId = hit.UnitId;
                    row.ScannedUnitCode = hit.Code;
                    row.ScannedUnitFactor = hit.Factor;
                }
                else if (request.ExactCode && !string.Equals(row.Sku, request.SearchTerm.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    results.Remove(row);
                }
            }
        }

        return Result<List<SearchSellableProducts_Response>>.Success(results);
    }
}
