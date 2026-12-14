using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ProductVariants.Deactivate;

public class ProductVariant_Deactivate_Command : IRequest<Result<bool>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
}

public class ProductVariant_Deactivate_Handler : IRequestHandler<ProductVariant_Deactivate_Command, Result<bool>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public ProductVariant_Deactivate_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<bool>> Handle(
        ProductVariant_Deactivate_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var variant = await _context.ProductVariants
            .FirstOrDefaultAsync(v => v.Id == request.VariantId &&
                                      v.ProductId == request.ProductId &&
                                      v.TenantId == tenantId,
                                 cancellationToken);

        if (variant is null)
            return Result<bool>.Failure("Variant not found.");

        if (!variant.IsActive)
            return Result<bool>.Failure("Variant is already deactivated.");

        variant.IsActive = false;
        variant.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return Result<bool>.Success(true);
    }
}
