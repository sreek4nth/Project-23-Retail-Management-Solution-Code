using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Products;

// W1 slice 5c (NR-04): "brand is required" is a company setting, OFF by default.
// The final classification rule is customer decision DEC-06; this only provides the switch.
public static class BrandRule
{
    public const string SettingKey = "catalog.brand_required";
    public const string Message = "Brand is required. Choose a brand for this product.";

    public static async Task<bool> IsRequiredAsync(IAppDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        // The setting exists only at Group (company) level. A cleared value (null) means the default.
        var value = await context.ConfigurationValues.AsNoTracking()
            .Where(v => v.TenantId == tenantId && v.Key == SettingKey && v.Level == ConfigLevel.Group
                        && v.ScopeId == Guid.Empty && v.IsCurrent)
            .Select(v => v.Value)
            .FirstOrDefaultAsync(cancellationToken);

        value ??= SettingRegistry.Default.Find(SettingKey)?.DefaultValue;
        return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }
}