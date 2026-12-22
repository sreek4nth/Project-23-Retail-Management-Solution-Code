using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Common.Finance;

/// <summary>
/// W4 slice 1 (NR-16, NR-17; checks W4-01, W4-02): every customer and supplier money record belongs to the
/// books of one shop and its legal (GST) entity. Handlers may set the shop themselves (for example the
/// collection's shop, chosen on the screen); anything left empty is filled when saved, from the record it
/// comes from:
///   - customer ledger: a sale or void row from the sale's shop; a collection or its reversal from the
///     collection; an opening-due reversal from the opening row; otherwise the main shop;
///   - collection and supplier payment: the open shift's shop, else the main shop;
///   - supplier ledger: a payment row from the payment; a bill row from the shop that received the goods
///     of that order; a cash discount from its bill; a purchase return from its receipt or bill; else the
///     main shop.
/// The legal entity is always the shop's entity. The main shop is the first active shop by code (the same
/// rule as stock placement). A group with no shops keeps both empty (single-store C4 behaviour).
/// Nothing here decides a customer policy: which entity owes or is owed across shops (DEC-01) is not
/// inferred; a record simply belongs to the shop where it was posted.
/// </summary>
public static class FinanceBooks
{
    public sealed record Book(Guid? ShopId, Guid? LegalEntityId)
    {
        public static readonly Book None = new(null, null);
    }

    /// <summary>The main shop (first active shop by code) and its entity; empty when the group has no shops.</summary>
    public static async Task<Book> MainAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var shop = await db.Shops.AsNoTracking().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId && s.IsActive)
            .OrderBy(s => s.Code).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.LegalEntityId })
            .FirstOrDefaultAsync(ct);
        return shop is null ? Book.None : new Book(shop.Id, shop.LegalEntityId);
    }

    /// <summary>The book of a given shop (must be in this group); the main shop when none is given.</summary>
    public static async Task<Book> OfShopAsync(IAppDbContext db, Guid tenantId, Guid? shopId, CancellationToken ct)
    {
        if (shopId is null) return await MainAsync(db, tenantId, ct);
        var shop = await db.Shops.AsNoTracking().IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId && s.Id == shopId)
            .Select(s => new { s.Id, s.LegalEntityId })
            .FirstOrDefaultAsync(ct);
        return shop is null ? await MainAsync(db, tenantId, ct) : new Book(shop.Id, shop.LegalEntityId);
    }

    /// <summary>
    /// The book for a collection or payment: the shift's shop when there is a shift, else the shop chosen
    /// on the screen (the user must be able to see it), else the main shop. Returns an error text when a
    /// chosen shop is not allowed.
    /// </summary>
    public static async Task<(Book Book, string? Error)> ForPostingAsync(
        IAppDbContext db, Guid tenantId, Guid userId, string? role, Guid? shiftId, Guid? requestedShopId, CancellationToken ct)
    {
        if (shiftId is Guid sid)
        {
            var shiftShop = await db.Shifts.AsNoTracking().IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId && s.Id == sid).Select(s => s.ShopId).FirstOrDefaultAsync(ct);
            if (shiftShop is not null) return (await OfShopAsync(db, tenantId, shiftShop, ct), null);
        }
        if (requestedShopId is Guid shopId)
        {
            if (!await ShopScopeService.UserHasAsync(db, tenantId, userId, role, shopId, ShopCapability.View, ct))
                return (Book.None, "You cannot post for that shop.");
            return (await OfShopAsync(db, tenantId, shopId, ct), null);
        }
        return (await MainAsync(db, tenantId, ct), null);
    }

    /// <summary>
    /// Fills ShopId and LegalEntityId on added customer/supplier money records that do not have them yet.
    /// Called by the DbContext before saving. Returns quickly when nothing relevant was added.
    /// </summary>
    public static async Task AssignAsync(DbContext ctx, CancellationToken ct)
    {
        var tracker = ctx.ChangeTracker;
        var collections = tracker.Entries<CustomerCollection>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        var payments = tracker.Entries<SupplierPayment>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        var customerRows = tracker.Entries<CustomerLedger>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        var supplierRows = tracker.Entries<SupplierLedger>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        if (collections.Count + payments.Count + customerRows.Count + supplierRows.Count == 0) return;

        var db = (IAppDbContext)ctx;
        var shopsByTenant = new Dictionary<Guid, Dictionary<Guid, Guid>>();   // tenant -> shop -> entity
        var mainByTenant = new Dictionary<Guid, Book>();

        async Task<Dictionary<Guid, Guid>> Shops(Guid tenantId)
        {
            if (!shopsByTenant.TryGetValue(tenantId, out var map))
            {
                map = await db.Shops.AsNoTracking().IgnoreQueryFilters().Where(s => s.TenantId == tenantId)
                    .ToDictionaryAsync(s => s.Id, s => s.LegalEntityId, ct);
                shopsByTenant[tenantId] = map;
            }
            return map;
        }
        async Task<Book> Main(Guid tenantId)
        {
            if (!mainByTenant.TryGetValue(tenantId, out var b)) mainByTenant[tenantId] = b = await MainAsync(db, tenantId, ct);
            return b;
        }
        async Task<Book> OfShop(Guid tenantId, Guid? shopId)
        {
            if (shopId is Guid id && (await Shops(tenantId)).TryGetValue(id, out var entity)) return new Book(id, entity);
            return await Main(tenantId);
        }
        async Task<Guid?> ShiftShop(Guid tenantId, Guid? shiftId) => shiftId is Guid sid
            ? await db.Shifts.AsNoTracking().IgnoreQueryFilters().Where(s => s.TenantId == tenantId && s.Id == sid).Select(s => s.ShopId).FirstOrDefaultAsync(ct)
            : null;
        async Task<Book> BillShop(Guid tenantId, Guid billId)
        {
            var poId = await db.SupplierBills.AsNoTracking().IgnoreQueryFilters()
                .Where(b => b.TenantId == tenantId && b.Id == billId).Select(b => b.PurchaseOrderId).FirstOrDefaultAsync(ct);
            Guid? shop = null;
            if (poId is Guid po)
                shop = await db.GoodsReceipts.AsNoTracking().IgnoreQueryFilters()
                    .Where(g => g.TenantId == tenantId && g.PurchaseOrderId == po && g.ReceivingShopId != null)
                    .OrderBy(g => g.CreatedAt).Select(g => g.ReceivingShopId).FirstOrDefaultAsync(ct);
            return await OfShop(tenantId, shop);
        }
        foreach (var c in collections.Where(c => c.LegalEntityId is null))
        {
            var shop = c.ShopId ?? await ShiftShop(c.TenantId, c.ShiftId);
            var b = await OfShop(c.TenantId, shop);
            c.ShopId = b.ShopId; c.LegalEntityId = b.LegalEntityId;
        }
        foreach (var p in payments.Where(p => p.LegalEntityId is null))
        {
            var shop = p.ShopId ?? await ShiftShop(p.TenantId, p.ShiftId);
            var b = await OfShop(p.TenantId, shop);
            p.ShopId = b.ShopId; p.LegalEntityId = b.LegalEntityId;
        }

        foreach (var row in customerRows.Where(r => r.LegalEntityId is null))
        {
            Guid? shop = row.ShopId;
            if (shop is null && row.ReferenceId is Guid refId)
            {
                switch (row.ReferenceType)
                {
                    case "Sale":
                    case "SaleVoid":
                        shop = tracker.Entries<Sale>().Select(e => e.Entity).FirstOrDefault(s => s.Id == refId)?.ShopId
                               ?? await db.Sales.AsNoTracking().IgnoreQueryFilters().Where(s => s.TenantId == row.TenantId && s.Id == refId).Select(s => s.ShopId).FirstOrDefaultAsync(ct);
                        break;
                    case "Collection":
                    case "CollectionReversal":
                        var tracked = collections.FirstOrDefault(c => c.Id == refId)
                                      ?? tracker.Entries<CustomerCollection>().Select(e => e.Entity).FirstOrDefault(c => c.Id == refId);
                        shop = tracked?.ShopId
                               ?? await db.CustomerCollections.AsNoTracking().IgnoreQueryFilters().Where(c => c.TenantId == row.TenantId && c.Id == refId).Select(c => c.ShopId).FirstOrDefaultAsync(ct);
                        break;
                    case "OpeningBalanceReversal":
                        shop = await db.CustomerLedgers.AsNoTracking().IgnoreQueryFilters().Where(l => l.TenantId == row.TenantId && l.Id == refId).Select(l => l.ShopId).FirstOrDefaultAsync(ct);
                        break;
                }
            }
            var b = await OfShop(row.TenantId, shop);
            row.ShopId = b.ShopId; row.LegalEntityId = b.LegalEntityId;
        }

        foreach (var row in supplierRows.Where(r => r.LegalEntityId is null))
        {
            Book b;
            if (row.ShopId is not null) b = await OfShop(row.TenantId, row.ShopId);
            else switch (row.MovementType)
            {
                case SupplierLedgerMovementType.PaymentPosted:
                case SupplierLedgerMovementType.PaymentReversed:
                    var pay = payments.FirstOrDefault(p => p.Id == row.ReferenceId);
                    var payShop = pay?.ShopId ?? await db.SupplierPayments.AsNoTracking().IgnoreQueryFilters()
                        .Where(p => p.TenantId == row.TenantId && p.Id == row.ReferenceId).Select(p => p.ShopId).FirstOrDefaultAsync(ct);
                    b = await OfShop(row.TenantId, payShop);
                    break;
                case SupplierLedgerMovementType.BillPosted:
                    b = await BillShop(row.TenantId, row.ReferenceId);
                    break;
                case SupplierLedgerMovementType.CashDiscount:
                case SupplierLedgerMovementType.CashDiscountReversal:
                    var billId = tracker.Entries<SupplierCashDiscount>().Select(e => e.Entity).FirstOrDefault(d => d.Id == row.ReferenceId)?.SupplierBillId
                                 ?? await db.SupplierCashDiscounts.AsNoTracking().IgnoreQueryFilters()
                                     .Where(d => d.TenantId == row.TenantId && d.Id == row.ReferenceId).Select(d => (Guid?)d.SupplierBillId).FirstOrDefaultAsync(ct);
                    b = billId is Guid bid ? await BillShop(row.TenantId, bid) : await Main(row.TenantId);
                    break;
                case SupplierLedgerMovementType.PurchaseReturnCredit:
                    Guid? grId = null, retBill = null;
                    var ret = tracker.Entries<PurchaseReturn>().Select(e => e.Entity).FirstOrDefault(r => r.Id == row.ReferenceId);
                    if (ret is not null) { grId = ret.GoodsReceiptId; retBill = ret.SupplierBillId; }
                    else
                    {
                        var saved = await db.PurchaseReturns.AsNoTracking().IgnoreQueryFilters()
                            .Where(r => r.TenantId == row.TenantId && r.Id == row.ReferenceId)
                            .Select(r => new { r.GoodsReceiptId, r.SupplierBillId }).FirstOrDefaultAsync(ct);
                        if (saved is not null) { grId = saved.GoodsReceiptId; retBill = saved.SupplierBillId; }
                    }
                    Guid? grShop = grId is Guid g
                        ? await db.GoodsReceipts.AsNoTracking().IgnoreQueryFilters().Where(r => r.TenantId == row.TenantId && r.Id == g).Select(r => r.ReceivingShopId).FirstOrDefaultAsync(ct)
                        : null;
                    b = grShop is not null ? await OfShop(row.TenantId, grShop)
                        : retBill is Guid rb ? await BillShop(row.TenantId, rb) : await Main(row.TenantId);
                    break;
                default:
                    b = await Main(row.TenantId);
                    break;
            }
            row.ShopId = b.ShopId; row.LegalEntityId = b.LegalEntityId;
        }
    }
}
