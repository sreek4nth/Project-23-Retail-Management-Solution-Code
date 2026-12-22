using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Settings;

/// <summary>
/// W4 slice 5: the value of a setting for a shop, by the same precedence as the effective settings screen
/// (Shop, then its legal entity, then the group, then the platform default). User and counter values are not
/// used here: these settings are business rules of a shop, not personal choices.
/// </summary>
public static class ShopSettings
{
    public static async Task<string> ValueAsync(IAppDbContext db, Guid tenantId, Guid? shopId, string key, CancellationToken ct)
    {
        var definition = SettingRegistry.Default.Find(key) ?? throw new InvalidOperationException($"Unknown setting {key}.");
        var chain = new List<(ConfigLevel Level, Guid ScopeId)>();
        if (shopId is Guid sid)
        {
            chain.Add((ConfigLevel.Shop, sid));
            var entity = await db.Shops.AsNoTracking().IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId && s.Id == sid).Select(s => (Guid?)s.LegalEntityId).FirstOrDefaultAsync(ct);
            if (entity is Guid eid) chain.Add((ConfigLevel.LegalEntity, eid));
        }
        chain.Add((ConfigLevel.Group, Guid.Empty));
        var ids = chain.Select(c => c.ScopeId).ToList();
        var stored = await db.ConfigurationValues.AsNoTracking().IgnoreQueryFilters()
            .Where(v => v.TenantId == tenantId && v.Key == key && v.IsCurrent && ids.Contains(v.ScopeId))
            .Select(v => new { v.Level, v.ScopeId, v.Value }).ToListAsync(ct);
        foreach (var (level, scopeId) in chain)
        {
            if (!definition.AllowedLevels.Contains(level)) continue;
            var hit = stored.FirstOrDefault(v => v.Level == level && v.ScopeId == scopeId);
            if (hit is not null) return hit.Value ?? definition.DefaultValue;
        }
        return definition.DefaultValue;
    }
}
