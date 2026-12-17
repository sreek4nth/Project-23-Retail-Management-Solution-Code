using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Products.GetAll;

public class Product_GetAll_Query : IRequest<Result<List<Product_GetAll_Response>>>
{
    public bool? IsActive { get; set; } = true;
    public Guid? CategoryId { get; set; }
    public Guid? BrandId { get; set; }
}

public class Product_GetAll_Response
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public Guid CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public Guid? BrandId { get; set; }
    public string? BrandName { get; set; }
    public string? Description { get; set; }
    public string? HsnCode { get; set; }
    public decimal GstRate { get; set; }
    public bool IsTaxInclusive { get; set; }
    public bool IsActive { get; set; }
    public int VariantCount { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Product_GetAll_Handler : IRequestHandler<Product_GetAll_Query, Result<List<Product_GetAll_Response>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Product_GetAll_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<List<Product_GetAll_Response>>> Handle(
        Product_GetAll_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var query = _context.Products
            .Include(p => p.Category)
            .Include(p => p.Brand)
            .Include(p => p.Variants)
            .Where(p => p.TenantId == tenantId);

        if (request.IsActive.HasValue)
            query = query.Where(p => p.IsActive == request.IsActive.Value);

        if (request.CategoryId.HasValue)
            query = query.Where(p => p.CategoryId == request.CategoryId.Value);

        if (request.BrandId.HasValue)
            query = query.Where(p => p.BrandId == request.BrandId.Value);

        var products = await query
            .OrderBy(p => p.Name)
            .Select(p => new Product_GetAll_Response
            {
                Id = p.Id,
                Name = p.Name,
                ProductCode = p.ProductCode,
                CategoryId = p.CategoryId,
                CategoryName = p.Category.Name,
                BrandId = p.BrandId,
                BrandName = p.Brand != null ? p.Brand.Name : null,
                Description = p.Description,
                HsnCode = p.HsnCode,
                GstRate = p.GstRate,
                IsTaxInclusive = p.IsTaxInclusive,
                IsActive = p.IsActive,
                VariantCount = p.Variants.Count(v => v.IsActive),
                CreatedAt = p.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return Result<List<Product_GetAll_Response>>.Success(products);
    }
}