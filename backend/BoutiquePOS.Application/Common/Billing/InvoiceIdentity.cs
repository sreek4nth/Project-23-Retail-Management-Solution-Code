using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Billing;

/// <summary>
/// W6 F-84 (cross-track finding from P24): the seller name and GSTIN printed on a bill come from the legal
/// entity of the shop that bills it, not always from the one GST settings row.
///   - No shops set up (single store, C4) or the shop is in the MAIN entity (the entity of the main shop):
///     the GST settings page, exactly as before (if it has no active row, the entity's own details).
///   - Any other entity: its own name and GSTIN. If it has no GSTIN, billing there is refused
///     (<see cref="GstinMissing"/>), so a bill never carries another business's GST number.
/// The GST type stays the GST settings default. Saved bills keep their snapshot and are never changed.
/// One invoice series per group remains (GAP-W1-021); a series per entity and documents across entities
/// wait for DEC-01. Enforced on the server.
/// </summary>
public static class InvoiceIdentity
{
    public const string GstinMissing = "entity_gstin_missing";

    public sealed record Identity(string? SellerName, string? Gstin, GstType? GstType, Guid? LegalEntityId);

    public static async Task<(Identity? Identity, string? Error)> ForShopAsync(
        IAppDbContext db, Guid tenantId, Guid? shopId, CancellationToken ct)
    {
        var settings = await db.GstConfigurations.AsNoTracking()
            .Where(g => g.TenantId == tenantId && g.IsActive)
            .Select(g => new { g.LegalBusinessName, g.GstRegistrationNumber, g.DefaultGstType })
            .FirstOrDefaultAsync(ct);
        var fromSettings = new Identity(settings?.LegalBusinessName, settings?.GstRegistrationNumber, settings?.DefaultGstType, null);

        var main = await FinanceBooks.MainAsync(db, tenantId, ct);
        if (main.ShopId is null) return (fromSettings, null);   // shops not set up: C4 behaviour

        var book = shopId is Guid s ? await FinanceBooks.OfShopAsync(db, tenantId, s, ct) : main;
        if (book.LegalEntityId is not Guid entityId) return (fromSettings, null);

        var entity = await db.LegalEntities.AsNoTracking().IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId && e.Id == entityId)
            .Select(e => new { e.Id, e.Name, e.Gstin })
            .FirstOrDefaultAsync(ct);
        if (entity is null) return (fromSettings, null);

        if (entityId == main.LegalEntityId)
            return settings is not null
                ? (fromSettings with { LegalEntityId = entityId }, null)
                : (new Identity(entity.Name, entity.Gstin, null, entityId), null);

        if (string.IsNullOrWhiteSpace(entity.Gstin))
            return (null, $"The business '{entity.Name}' has no GST number. The owner must add it (Organization page) before bills can be made at this shop.");

        return (new Identity(entity.Name, entity.Gstin, settings?.DefaultGstType, entityId), null);
    }
}
