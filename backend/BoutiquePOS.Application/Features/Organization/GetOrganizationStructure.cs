using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

// W1 NR-01: read the current group's structure as a tree: legal entities -> shops -> godowns / counters.
// Read-only. W1 slice 2b: filtered to the shops the current user may View (owners: all shops).

public class GetOrganizationStructure_Query : IRequest<Result<List<LegalEntityNode>>>
{
    public bool IncludeInactive { get; set; }
}

public class LegalEntityNode
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Gstin { get; set; }
    public bool IsActive { get; set; }
    public List<ShopNode> Shops { get; set; } = new();
}

public class ShopNode
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public List<LocationNode> Godowns { get; set; } = new();
    public List<LocationNode> Counters { get; set; } = new();
}

public class LocationNode
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public class GetOrganizationStructure_Handler : IRequestHandler<GetOrganizationStructure_Query, Result<List<LegalEntityNode>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly IShopScopeService _scope;

    public GetOrganizationStructure_Handler(IAppDbContext context, ITenantContext tenant, IShopScopeService scope)
    {
        _context = context;
        _tenant = tenant;
        _scope = scope;
    }

    public async Task<Result<List<LegalEntityNode>>> Handle(GetOrganizationStructure_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var all = request.IncludeInactive;
        var view = await _scope.GetScopeAsync(ShopCapability.View, cancellationToken);

        var entities = await _context.LegalEntities.AsNoTracking()
            .Where(e => e.TenantId == tenantId && (all || e.IsActive))
            .OrderBy(e => e.Name).ToListAsync(cancellationToken);
        var shops = await _context.Shops.AsNoTracking()
            .Where(s => s.TenantId == tenantId && (all || s.IsActive))
            .OrderBy(s => s.Code).ToListAsync(cancellationToken);
                    shops = shops.Where(s => view.Includes(s.Id)).ToList();
        if (!view.AllShops)
        {
            // Staff see only the entities that contain a shop they may view.
            var visibleEntityIds = shops.Select(s => s.LegalEntityId).ToHashSet();
            entities = entities.Where(e => visibleEntityIds.Contains(e.Id)).ToList();
        }
        var godowns = await _context.Godowns.AsNoTracking()
            .Where(g => g.TenantId == tenantId && (all || g.IsActive))
            .OrderBy(g => g.Code).ToListAsync(cancellationToken);
        var counters = await _context.Counters.AsNoTracking()
            .Where(c => c.TenantId == tenantId && (all || c.IsActive))
            .OrderBy(c => c.Code).ToListAsync(cancellationToken);

        var tree = entities.Select(e => new LegalEntityNode
        {
            Id = e.Id, Name = e.Name, Gstin = e.Gstin, IsActive = e.IsActive,
            Shops = shops.Where(s => s.LegalEntityId == e.Id).Select(s => new ShopNode
            {
                Id = s.Id, Code = s.Code, Name = s.Name, IsActive = s.IsActive,
                Godowns = godowns.Where(g => g.ShopId == s.Id)
                    .Select(g => new LocationNode { Id = g.Id, Code = g.Code, Name = g.Name, IsActive = g.IsActive }).ToList(),
                Counters = counters.Where(c => c.ShopId == s.Id)
                    .Select(c => new LocationNode { Id = c.Id, Code = c.Code, Name = c.Name, IsActive = c.IsActive }).ToList(),
            }).ToList(),
        }).ToList();

        return Result<List<LegalEntityNode>>.Success(tree);
    }
}