using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Rates;

// W1 slice 7c (NR-06): selling rates on bill lines.
// The server takes the price from the item's rate in the chosen slot; it never trusts a price from the screen.
// "billing.cashier_can_choose_rate" (default OFF) decides whether a cashier may choose a rate; Owner and
// Manager always may. The real rule and the rate names are customer decision DEC-03.
public static class BillingRates
{
    public const string CashierSettingKey = "billing.cashier_can_choose_rate";

    /// <summary>Company-level value of a setting, or its default when not set or cleared.</summary>
    private static async Task<string?> CompanyValueAsync(IAppDbContext db, Guid tenantId, string key, CancellationToken ct)
    {
        var value = await db.ConfigurationValues.AsNoTracking()
            .Where(v => v.TenantId == tenantId && v.Key == key && v.Level == ConfigLevel.Group
                        && v.ScopeId == Guid.Empty && v.IsCurrent)
            .Select(v => v.Value)
            .FirstOrDefaultAsync(ct);
        return value ?? SettingRegistry.Default.Find(key)?.DefaultValue;
    }

    public static async Task<bool> CashierMayChooseAsync(IAppDbContext db, Guid tenantId, CancellationToken ct) =>
        string.Equals(await CompanyValueAsync(db, tenantId, CashierSettingKey, ct), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Name of a rate slot as set now ("Rate 2" when not named).</summary>
    public static async Task<string> NameAsync(IAppDbContext db, Guid tenantId, int slot, CancellationToken ct)
    {
        var name = (await CompanyValueAsync(db, tenantId, $"catalog.rate_name_{slot}", ct))?.Trim();
        return string.IsNullOrEmpty(name) ? $"Rate {slot}" : name;
    }
}
