using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Products.GetAll;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Products.GetPage;

// W1 slice 5b-1: active products, one page at a time, with an optional search on name or code.
public class Product_GetPage_Query : IRequest<Result<Product_GetPage_Response>>
{
    public string? Search { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? BrandId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public class Product_GetPage_Response
{
    public List<Product_GetAll_Response> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int TotalPages { get; set; }
}

public class Product_GetPage_Handler : IRequestHandler<Product_GetPage_Query, Result<Product_GetPage_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public Product_GetPage_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<Product_GetPage_Response>> Handle(Product_GetPage_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var query = _context.Products.AsNoTracking().Where(p => p.TenantId == tenantId && p.IsActive);

        if (request.CategoryId.HasValue)
            query = query.Where(p => p.CategoryId == request.CategoryId.Value);

        if (request.BrandId.HasValue)
            query = query.Where(p => p.BrandId == request.BrandId.Value);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var text = request.Search.Trim().ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(text) || p.ProductCode.ToLower().Contains(text));
        }

        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        // A page after the last one gives the last page (for example after the last item on it was deactivated).
        var page = Math.Clamp(request.Page, 1, totalPages);

        var items = await query
            .OrderBy(p => p.Name)
            .ThenBy(p => p.ProductCode)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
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

        return Result<Product_GetPage_Response>.Success(new Product_GetPage_Response
        {
            Items = items, TotalCount = totalCount, Page = page, TotalPages = totalPages,
        });
    }
}