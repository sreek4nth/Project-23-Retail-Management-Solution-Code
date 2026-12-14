using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Categories.Update;

public class Category_Update_Handler : IRequestHandler<Category_Update_Command, Result<Category_Update_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Category_Update_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Category_Update_Response>> Handle(
        Category_Update_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var category = await _context.Categories
            .FirstOrDefaultAsync(c => c.Id == request.Id && c.TenantId == tenantId, cancellationToken);

        if (category is null)
            return Result<Category_Update_Response>.Failure("Category not found.");

        // Check for name conflict with another category in the same tenant
        var nameConflict = await _context.Categories
            .AnyAsync(c => c.TenantId == tenantId &&
                           c.Name == request.Name &&
                           c.Id != request.Id &&
                           c.IsActive,
                      cancellationToken);

        if (nameConflict)
            return Result<Category_Update_Response>.Failure(
                $"A category named '{request.Name}' already exists.");

        category.Name = request.Name.Trim();
        category.Description = request.Description?.Trim();
        category.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return Result<Category_Update_Response>.Success(new Category_Update_Response
        {
            Id = category.Id,
            Name = category.Name,
            Description = category.Description,
            IsActive = category.IsActive,
            UpdatedAt = category.UpdatedAt
        });
    }
}
