using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Categories.Create;

public class Category_Create_Handler : IRequestHandler<Category_Create_Command, Result<Category_Create_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Category_Create_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Category_Create_Response>> Handle(
        Category_Create_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var exists = await _context.Categories
            .AnyAsync(c => c.TenantId == tenantId &&
                           c.Name == request.Name &&
                           c.IsActive,
                      cancellationToken);

        if (exists)
            return Result<Category_Create_Response>.Failure(
                $"A category named '{request.Name}' already exists.");

        var category = new Category
        {
            TenantId = tenantId,
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            IsActive = true
        };

        _context.Categories.Add(category);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<Category_Create_Response>.Success(new Category_Create_Response
        {
            Id = category.Id,
            Name = category.Name,
            Description = category.Description,
            IsActive = category.IsActive,
            CreatedAt = category.CreatedAt
        });
    }
}
