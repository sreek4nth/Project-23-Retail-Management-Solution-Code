using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ProductVariants.GetAll;

public class ProductVariant_GetAll_Query : IRequest<Result<List<ProductVariant_GetAll_Response>>>
{
    public Guid ProductId { get; set; }
    public bool? IsActive { get; set; } = true;
}

public class ProductVariant_GetAll_Response
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    // W2 slice 3: null when the user may not see cost (GAP-W1-024).
    public decimal? CostPrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal? Mrp { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ProductVariant_GetAll_Handler : IRequestHandler<ProductVariant_GetAll_Query, Result<List<ProductVariant_GetAll_Response>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _user;

    public ProductVariant_GetAll_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext user)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<List<ProductVariant_GetAll_Response>>> Handle(
        ProductVariant_GetAll_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // Verify product belongs to this tenant
        var productExists = await _context.Products
            .AnyAsync(p => p.Id == request.ProductId && p.TenantId == tenantId, cancellationToken);

        if (!productExists)
            return Result<List<ProductVariant_GetAll_Response>>.Failure("Product not found.");

        var query = _context.ProductVariants
            .Where(v => v.TenantId == tenantId && v.ProductId == request.ProductId);

        if (request.IsActive.HasValue)
            query = query.Where(v => v.IsActive == request.IsActive.Value);

        var variants = await query
            .OrderBy(v => v.Sku)
            .Select(v => new ProductVariant_GetAll_Response
            {
                Id = v.Id,
                ProductId = v.ProductId,
                Sku = v.Sku,
                Size = v.Size,
                Color = v.Color,
                CostPrice = v.CostPrice,
                SellingPrice = v.SellingPrice,
                Mrp = v.Mrp,
                IsActive = v.IsActive,
                CreatedAt = v.CreatedAt
            })
            .ToListAsync(cancellationToken);

        // W2 slice 3 (GAP-W1-024): cost is left out for users who may not see it.
        if (!await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewCostAsync(_context, tenantId, _user.UserId, _user.Role, cancellationToken))
            variants.ForEach(v => v.CostPrice = null);

        return Result<List<ProductVariant_GetAll_Response>>.Success(variants);
    }
}
