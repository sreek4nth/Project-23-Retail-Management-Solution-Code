using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Brands.Deactivate;

public class Brand_Deactivate_Command : IRequest<Result<bool>>
{
    public Guid Id { get; set; }
}

public class Brand_Deactivate_Handler : IRequestHandler<Brand_Deactivate_Command, Result<bool>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Brand_Deactivate_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<bool>> Handle(
        Brand_Deactivate_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var brand = await _context.Brands
            .FirstOrDefaultAsync(b => b.Id == request.Id && b.TenantId == tenantId, cancellationToken);

        if (brand is null)
            return Result<bool>.Failure("Brand not found.");

        if (!brand.IsActive)
            return Result<bool>.Failure("Brand is already deactivated.");

        brand.IsActive = false;
        brand.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return Result<bool>.Success(true);
    }
}
