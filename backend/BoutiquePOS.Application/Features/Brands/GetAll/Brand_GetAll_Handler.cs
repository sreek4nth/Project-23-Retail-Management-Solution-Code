using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Brands.GetAll;

public class Brand_GetAll_Handler : IRequestHandler<Brand_GetAll_Query, Result<List<Brand_GetAll_Response>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Brand_GetAll_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<List<Brand_GetAll_Response>>> Handle(
        Brand_GetAll_Query request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var query = _context.Brands.Where(b => b.TenantId == tenantId);

        if (request.IsActive.HasValue)
            query = query.Where(b => b.IsActive == request.IsActive.Value);

        var brands = await query
            .OrderBy(b => b.Name)
            .Select(b => new Brand_GetAll_Response
            {
                Id = b.Id,
                Name = b.Name,
                Description = b.Description,
                IsActive = b.IsActive,
                CreatedAt = b.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return Result<List<Brand_GetAll_Response>>.Success(brands);
    }
}
