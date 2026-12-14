using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Categories.Deactivate;

public class Category_Deactivate_Handler : IRequestHandler<Category_Deactivate_Command, Result<bool>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Category_Deactivate_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<bool>> Handle(
        Category_Deactivate_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var category = await _context.Categories
            .FirstOrDefaultAsync(c => c.Id == request.Id && c.TenantId == tenantId, cancellationToken);

        if (category is null)
            return Result<bool>.Failure("Category not found.");

        if (!category.IsActive)
            return Result<bool>.Failure("Category is already deactivated.");

        category.IsActive = false;
        category.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return Result<bool>.Success(true);
    }
}
