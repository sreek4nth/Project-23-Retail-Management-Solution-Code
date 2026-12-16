using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Settings;

// W1 NR-22 / ENG-06: effective settings for the current user at an optional shop and counter,
// with the level each value came from. Precedence: User > Counter > Shop > LegalEntity > Group > Platform.
// The caller must be allowed to view the shop; an unknown or out-of-scope shop/counter is NOT_FOUND.

public class GetEffectiveSettings_Query : IRequest<Result<List<EffectiveSetting>>>
{
    public Guid? ShopId { get; set; }
    public Guid? CounterId { get; set; }
}

public class EffectiveSetting
{
    public string Key { get; set; } = string.Empty;
    public string? Value { get; set; }
    /// <summary>"Platform", "Group", "LegalEntity", "Shop", "Counter" or "User".</summary>
    public string Source { get; set; } = "Platform";
    public string Description { get; set; } = string.Empty;
}

public class GetEffectiveSettings_Handler : IRequestHandler<GetEffectiveSettings_Query, Result<List<EffectiveSetting>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IShopScopeService _scope;
    private readonly ISettingRegistry _registry;

    public GetEffectiveSettings_Handler(IAppDbContext context, ITenantContext tenant, ICurrentUserContext user,
        IShopScopeService scope, ISettingRegistry registry)
    {
        _context = context;
        _tenant = tenant;
        _user = user;
        _scope = scope;
        _registry = registry;
    }

    public async Task<Result<List<EffectiveSetting>>> Handle(GetEffectiveSettings_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var userId = _user.UserId;
        Guid? entityId = null;

        if (request.CounterId is not null && request.ShopId is null)
            return Result<List<EffectiveSetting>>.Failure("A counter needs its shop.", "INVALID_SCOPE");

        if (request.ShopId is { } shopId)
        {
            if (!await _scope.HasAsync(shopId, ShopCapability.View, cancellationToken))
                return Result<List<EffectiveSetting>>.Failure("Shop not found.", "NOT_FOUND");
            entityId = await _context.Shops.AsNoTracking()
                .Where(s => s.Id == shopId && s.TenantId == tenantId)
                .Select(s => (Guid?)s.LegalEntityId)
                .FirstOrDefaultAsync(cancellationToken);
            if (entityId is null)
                return Result<List<EffectiveSetting>>.Failure("Shop not found.", "NOT_FOUND");

            if (request.CounterId is { } counterId)
            {
                var counterOk = await _context.Counters.AsNoTracking()
                    .AnyAsync(c => c.Id == counterId && c.ShopId == shopId && c.TenantId == tenantId && c.IsActive, cancellationToken);
                if (!counterOk)
                    return Result<List<EffectiveSetting>>.Failure("Counter not found in this shop.", "NOT_FOUND");
            }
        }

        // (level, scope) pairs that apply, most specific first.
        var chain = new List<(ConfigLevel Level, Guid ScopeId)> { (ConfigLevel.User, userId) };
        if (request.CounterId is { } c) chain.Add((ConfigLevel.Counter, c));
        if (request.ShopId is { } s) chain.Add((ConfigLevel.Shop, s));
        if (entityId is { } e) chain.Add((ConfigLevel.LegalEntity, e));
        chain.Add((ConfigLevel.Group, Guid.Empty));

        var scopeIds = chain.Select(x => x.ScopeId).Distinct().ToList();
        var stored = await _context.ConfigurationValues.AsNoTracking()
            .Where(v => v.TenantId == tenantId && v.IsCurrent && scopeIds.Contains(v.ScopeId))
            .ToListAsync(cancellationToken);

        var result = new List<EffectiveSetting>();
        foreach (var definition in _registry.All.OrderBy(d => d.Key))
        {
            var effective = new EffectiveSetting
            {
                Key = definition.Key, Value = definition.DefaultValue, Source = "Platform", Description = definition.Description,
            };
            foreach (var (level, scopeId) in chain)
            {
                if (!definition.AllowedLevels.Contains(level)) continue;
                var hit = stored.FirstOrDefault(v => v.Key == definition.Key && v.Level == level && v.ScopeId == scopeId);
                if (hit is null) continue;
                effective.Value = hit.Value;
                effective.Source = level.ToString();
                break;
            }
            if (definition.IsSecret) effective.Value = "***";
            result.Add(effective);
        }

        return Result<List<EffectiveSetting>>.Success(result);
    }
}