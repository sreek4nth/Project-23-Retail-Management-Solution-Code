using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Categories.GetAll;

public class Category_GetAll_Handler : IRequestHandler<Category_GetAll_Query, Result<List<Category_GetAll_Response>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Category_GetAll_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<List<Category_GetAll_Response>>> Handle(
        Category_GetAll_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var query = _context.Categories
            .Where(c => c.TenantId == tenantId);

        if (request.IsActive.HasValue)
            query = query.Where(c => c.IsActive == request.IsActive.Value);

        var categories = await query
            .OrderBy(c => c.Name)
            .Select(c => new Category_GetAll_Response
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
                IsActive = c.IsActive,
                CreatedAt = c.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return Result<List<Category_GetAll_Response>>.Success(categories);
    }
}
