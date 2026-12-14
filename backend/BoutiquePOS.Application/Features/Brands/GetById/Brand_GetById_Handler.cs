using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Brands.GetById;

public class Brand_GetById_Query : IRequest<Result<Brand_GetById_Response>>
{
    public Guid Id { get; set; }
}

public class Brand_GetById_Response
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class Brand_GetById_Handler : IRequestHandler<Brand_GetById_Query, Result<Brand_GetById_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Brand_GetById_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Brand_GetById_Response>> Handle(
        Brand_GetById_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var brand = await _context.Brands
            .Where(b => b.Id == request.Id && b.TenantId == tenantId)
            .Select(b => new Brand_GetById_Response
            {
                Id = b.Id,
                Name = b.Name,
                Description = b.Description,
                IsActive = b.IsActive,
                CreatedAt = b.CreatedAt,
                UpdatedAt = b.UpdatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (brand is null)
            return Result<Brand_GetById_Response>.Failure("Brand not found.");

        return Result<Brand_GetById_Response>.Success(brand);
    }
}
