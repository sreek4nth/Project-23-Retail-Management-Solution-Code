using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ProductVariants.GetById;

public class ProductVariant_GetById_Query : IRequest<Result<ProductVariant_GetById_Response>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
}

public class ProductVariant_GetById_Response
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    // W2 slice 3: null when the user may not see cost (GAP-W1-024).
    public decimal? CostPrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal? Mrp { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class ProductVariant_GetById_Handler : IRequestHandler<ProductVariant_GetById_Query, Result<ProductVariant_GetById_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserContext _user;

    public ProductVariant_GetById_Handler(IAppDbContext context, ITenantContext tenantContext, ICurrentUserContext user)
    {
        _context = context;
        _tenantContext = tenantContext;
        _user = user;
    }

    public async Task<Result<ProductVariant_GetById_Response>> Handle(
        ProductVariant_GetById_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var variant = await _context.ProductVariants
            .Include(v => v.Product)
            .Where(v => v.Id == request.VariantId &&
                        v.ProductId == request.ProductId &&
                        v.TenantId == tenantId)
            .Select(v => new ProductVariant_GetById_Response
            {
                Id = v.Id,
                ProductId = v.ProductId,
                ProductName = v.Product.Name,
                Sku = v.Sku,
                Size = v.Size,
                Color = v.Color,
                CostPrice = v.CostPrice,
                SellingPrice = v.SellingPrice,
                Mrp = v.Mrp,
                IsActive = v.IsActive,
                CreatedAt = v.CreatedAt,
                UpdatedAt = v.UpdatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (variant is null)
            return Result<ProductVariant_GetById_Response>.Failure("Variant not found.");

        // W2 slice 3 (GAP-W1-024): cost is left out for users who may not see it.
        if (!await BoutiquePOS.Application.Features.Organization.ShopScopeService.CanViewCostAsync(_context, tenantId, _user.UserId, _user.Role, cancellationToken))
            variant.CostPrice = null;

        return Result<ProductVariant_GetById_Response>.Success(variant);
    }
}
