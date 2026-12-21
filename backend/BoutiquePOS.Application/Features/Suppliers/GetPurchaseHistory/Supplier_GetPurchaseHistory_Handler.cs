using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Suppliers.GetPurchaseHistory;

// ── Query ─────────────────────────────────────────────────────────────────────

public class Supplier_GetPurchaseHistory_Query : IRequest<Result<List<Supplier_PurchaseHistory_Response>>>
{
    public Guid SupplierId { get; set; }
}

// ── Response ──────────────────────────────────────────────────────────────────

public class Supplier_PurchaseHistory_Response
{
    public Guid StockEntryId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string? VariantLabel { get; set; }
    public int Quantity { get; set; }
    // W2 slice 3: null when the user may not see cost (GAP-W1-024).
    public decimal? CostPrice { get; set; }
    public decimal? TotalValue { get; set; }
    public string? ReferenceNumber { get; set; }
    public DateOnly EntryDate { get; set; }
    public string? Notes { get; set; }
}

// ── Handler ───────────────────────────────────────────────────────────────────

public class Supplier_GetPurchaseHistory_Handler
    : IRequestHandler<Supplier_GetPurchaseHistory_Query, Result<List<Supplier_PurchaseHistory_Response>>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public Supplier_GetPurchaseHistory_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db     = db;
        _tenant = tenant;
        _user   = user;
    }

    public async Task<Result<List<Supplier_PurchaseHistory_Response>>> Handle(
        Supplier_GetPurchaseHistory_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // Verify supplier belongs to tenant before returning history
        var supplierExists = await _db.Suppliers
            .AnyAsync(s => s.Id == request.SupplierId && s.TenantId == tenantId, cancellationToken);

        if (!supplierExists)
            return Result<List<Supplier_PurchaseHistory_Response>>.Failure("Supplier not found.");

        var history = await _db.StockEntries
            .Include(se => se.ProductVariant)
                .ThenInclude(pv => pv.Product)
            .Where(se => se.TenantId == tenantId && se.SupplierId == request.SupplierId)
            .OrderByDescending(se => se.EntryDate)
            .Select(se => new Supplier_PurchaseHistory_Response
            {
                StockEntryId  = se.Id,
                ProductName   = se.ProductVariant.Product.Name,
                Sku           = se.ProductVariant.Sku,
                VariantLabel  = (se.ProductVariant.Size != null || se.ProductVariant.Color != null)
                                  ? $"{se.ProductVariant.Size} {se.ProductVariant.Color}".Trim()
                                  : null,
                Quantity      = se.Quantity,
                CostPrice     = (decimal?)se.CostPrice,
                TotalValue    = (decimal?)(se.Quantity * se.CostPrice),
                ReferenceNumber = se.ReferenceNumber,
                EntryDate     = se.EntryDate,
                Notes         = se.Notes,
            })
            .ToListAsync(cancellationToken);

        // W2 slice 3 (GAP-W1-024): purchase cost is left out for users who may not see cost.
        if (!await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewCostAsync(_db, tenantId, _user.UserId, _user.Role, cancellationToken))
            history.ForEach(h => { h.CostPrice = null; h.TotalValue = null; });

        return Result<List<Supplier_PurchaseHistory_Response>>.Success(history);
    }
}