using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Brands.Create;

public class Brand_Create_Handler : IRequestHandler<Brand_Create_Command, Result<Brand_Create_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Brand_Create_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Brand_Create_Response>> Handle(
        Brand_Create_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var exists = await _context.Brands
            .AnyAsync(b => b.TenantId == tenantId &&
                           b.Name == request.Name &&
                           b.IsActive,
                      cancellationToken);

        if (exists)
            return Result<Brand_Create_Response>.Failure(
                $"A brand named '{request.Name}' already exists.");

        var brand = new Brand
        {
            TenantId = tenantId,
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            IsActive = true
        };

        _context.Brands.Add(brand);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<Brand_Create_Response>.Success(new Brand_Create_Response
        {
            Id = brand.Id,
            Name = brand.Name,
            Description = brand.Description,
            IsActive = brand.IsActive,
            CreatedAt = brand.CreatedAt
        });
    }
}
