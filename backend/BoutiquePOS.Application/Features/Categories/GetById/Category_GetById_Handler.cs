using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Categories.GetById;

public class Category_GetById_Handler : IRequestHandler<Category_GetById_Query, Result<Category_GetById_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Category_GetById_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Category_GetById_Response>> Handle(
        Category_GetById_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var category = await _context.Categories
            .Where(c => c.Id == request.Id && c.TenantId == tenantId)
            .Select(c => new Category_GetById_Response
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
                IsActive = c.IsActive,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (category is null)
            return Result<Category_GetById_Response>.Failure("Category not found.");

        return Result<Category_GetById_Response>.Success(category);
    }
}
