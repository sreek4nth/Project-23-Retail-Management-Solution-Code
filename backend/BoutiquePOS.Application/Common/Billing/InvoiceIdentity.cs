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
///   - W6-C05: a named shop that cannot be found, or an entity that cannot be found, is refused
///     (<see cref="Unresolved"/>); there is no fallback to the GST settings row for them.
/// The GST type stays the GST settings default. Saved bills keep their snapshot and are never changed.
/// One invoice series per group remains (GAP-W1-021); a series per entity and documents across entities
/// wait for DEC-01. Enforced on the server.
/// </summary>
public static class InvoiceIdentity
{
    public const string GstinMissing = "entity_gstin_missing";
    // W6-C05: the shop or its legal entity cannot be found while shops are set up. Refused rather than
    // falling back to the GST settings row, so an unresolved shop never bills under the main entity's GSTIN.
    public const string Unresolved = "entity_unresolved";

    public sealed record Identity(string? SellerName, string? Gstin, GstType? GstType, Guid? LegalEntityId);

    public static async Task<(Identity? Identity, string? Error, string? Code)> ForShopAsync(
        IAppDbContext db, Guid tenantId, Guid? shopId, CancellationToken ct)
    {
        var settings = await db.GstConfigurations.AsNoTracking()
            .Where(g => g.TenantId == tenantId && g.IsActive)
            .Select(g => new { g.LegalBusinessName, g.GstRegistrationNumber, g.DefaultGstType })
            .FirstOrDefaultAsync(ct);
        var fromSettings = new Identity(settings?.LegalBusinessName, settings?.GstRegistrationNumber, settings?.DefaultGstType, null);

        var main = await FinanceBooks.MainAsync(db, tenantId, ct);
        if (main.ShopId is null) return (fromSettings, null, null);   // shops not set up: C4 behaviour

        // A bill without a shop belongs to the main shop's books (FinanceBooks), so it carries the main identity.
        // A named shop must exist in this group; it is not replaced by the main shop.
        Guid entityId;
        if (shopId is Guid s)
        {
            var shop = await db.Shops.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantId && x.Id == s)
                .Select(x => new { x.LegalEntityId })
                .FirstOrDefaultAsync(ct);
            if (shop is null)
                return (null, "This shop could not be found, so the bill cannot be given a seller and GST number. Check the shop and try again.", Unresolved);
            entityId = shop.LegalEntityId;
        }
        else if (main.LegalEntityId is Guid mainEntity) entityId = mainEntity;
        else return (null, "The main shop has no business set, so the bill cannot be given a seller and GST number.", Unresolved);

        var entity = await db.LegalEntities.AsNoTracking().IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId && e.Id == entityId)
            .Select(e => new { e.Id, e.Name, e.Gstin })
            .FirstOrDefaultAsync(ct);

        if (entityId == main.LegalEntityId)
        {
            if (settings is not null) return (fromSettings with { LegalEntityId = entityId }, null, null);
            if (entity is null)
                return (null, "The main shop's business could not be found, so the bill cannot be given a seller and GST number.", Unresolved);
            return (new Identity(entity.Name, entity.Gstin, null, entityId), null, null);
        }

        if (entity is null)
            return (null, "The business of this shop could not be found, so the bill cannot be given a seller and GST number.", Unresolved);
        if (string.IsNullOrWhiteSpace(entity.Gstin))
            return (null, $"The business '{entity.Name}' has no GST number. The owner must add it (Organization page) before bills can be made at this shop.", GstinMissing);

        return (new Identity(entity.Name, entity.Gstin, settings?.DefaultGstType, entityId), null, null);
    }
}
