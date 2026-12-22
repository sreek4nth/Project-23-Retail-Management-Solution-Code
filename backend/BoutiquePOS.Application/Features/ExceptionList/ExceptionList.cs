using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Entities.Finance;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ExceptionList;

// W4 slice 7 (OPS-08, CTL-06, CTL-09; check W4-06): one list of the inventory and payment problems that need a
// person, for the shops the owner or manager can see. It only reads; each line links to the screen where the
// problem is fixed. Nothing here changes stock, money or ledgers.
//   - UPI/card payment marked Exception (W4 slice 5);
//   - cross-shop delivery with a failed attempt, or pending for more than 3 days (W4 slice 6);
//   - stock below zero at a shop or godown;
//   - stock count waiting for approval;
//   - refund whose result is unknown or failed;
//   - customer whose balance is above the approved credit limit (group-wide, not per shop).

public class ExceptionItem
{
    public string Kind { get; set; } = string.Empty;
    public string Shop { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public decimal? Amount { get; set; }
    public DateTime At { get; set; }
    /// <summary>W4 slice 9a (manual check F-06): the shop's business day of the problem (day changes at the cutoff, not at midnight).</summary>
    public DateOnly BusinessDate { get; set; }
    /// <summary>The screen where the problem is fixed, opened at the right shop, day or item.</summary>
    public string Link { get; set; } = string.Empty;
}

public class GetExceptions_Query : IRequest<Result<List<ExceptionItem>>>
{
    public Guid? ShopId { get; set; }
}

public class GetExceptions_Handler : IRequestHandler<GetExceptions_Query, Result<List<ExceptionItem>>>
{
    public const int OldDeliveryDays = 3;

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IShopScopeService _scope;

    public GetExceptions_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IShopScopeService scope)
    {
        _db = db; _tenant = tenant; _user = user; _scope = scope;
    }

    public async Task<Result<List<ExceptionItem>>> Handle(GetExceptions_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<List<ExceptionItem>>.Failure("Only an owner or manager can see the exception list.", "exceptions_forbidden");

        var scope = await _scope.GetScopeAsync(ShopCapability.View, ct);
        var shops = await _db.Shops.AsNoTracking().Where(s => s.TenantId == tenantId)
            .Select(s => new { s.Id, s.Code, s.Name }).ToListAsync(ct);
        var ids = shops.Where(s => scope.Includes(s.Id) && (request.ShopId == null || s.Id == request.ShopId)).Select(s => s.Id).ToList();
        if (request.ShopId is Guid wanted && !ids.Contains(wanted))
            return Result<List<ExceptionItem>>.Failure("You cannot see that shop.", "shop_not_allowed");
        string ShopName(Guid? id) => id is Guid g && shops.FirstOrDefault(s => s.Id == g) is { } s ? $"{s.Code} · {s.Name}" : "All shops";

        var list = new List<ExceptionItem>();
        var config = await _db.ShopConfigurations.AsNoTracking().FirstOrDefaultAsync(c => c.TenantId == tenantId, ct) ?? new ShopConfiguration();
        DateOnly Day(DateTime at) => BusinessDayResolver.GetBusinessDate(at, config);

        // Payment exceptions. W4 slice 9a (F-06): the line names the bill or the customer, shows the business day
        // of the payment (not the day it was checked) and opens the DayBook of that shop and day.
        var tenders = await _db.TenderChecks.AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.IsCurrent && t.State == TenderCheckState.Exception && t.ShopId != null && ids.Contains(t.ShopId.Value))
            .ToListAsync(ct);
        var splitIds = tenders.Where(t => t.SourceType != "Collection").Select(t => t.SourceId).ToList();
        var splits = await (
            from ps in _db.PaymentSplits
            join p in _db.Payments on ps.PaymentId equals p.Id
            join s in _db.Sales on p.SaleId equals s.Id
            where splitIds.Contains(ps.Id)
            select new { ps.Id, s.CreatedAt, SaleId = s.Id }
        ).AsNoTracking().ToListAsync(ct);
        var splitSaleIds = splits.Select(s => s.SaleId).Distinct().ToList();
        var billNumbers = new Dictionary<Guid, string>();
        foreach (var inv in await _db.Invoices.AsNoTracking().Where(i => splitSaleIds.Contains(i.SaleId))
                     .Select(i => new { i.SaleId, i.InvoiceNumber }).ToListAsync(ct))
            billNumbers.TryAdd(inv.SaleId, inv.InvoiceNumber);
        var collectionIds = tenders.Where(t => t.SourceType == "Collection").Select(t => t.SourceId).ToList();
        var collections = await (
            from c in _db.CustomerCollections
            join cu in _db.Customers on c.CustomerId equals cu.Id
            where collectionIds.Contains(c.Id)
            select new { c.Id, c.CollectedAt, cu.Name }
        ).AsNoTracking().ToListAsync(ct);
        foreach (var t in tenders)
        {
            var split = t.SourceType == "Collection" ? null : splits.FirstOrDefault(s => s.Id == t.SourceId);
            var collection = t.SourceType == "Collection" ? collections.FirstOrDefault(c => c.Id == t.SourceId) : null;
            var paidAt = split?.CreatedAt ?? collection?.CollectedAt ?? t.CheckedAt;
            var reference = split is not null
                ? $"{t.PaymentMode} payment on bill {billNumbers.GetValueOrDefault(split.SaleId, split.SaleId.ToString("N")[..8])}"
                : collection is not null ? $"{t.PaymentMode} customer due payment from {collection.Name}"
                : $"{t.PaymentMode} payment";
            list.Add(new ExceptionItem
            {
                Kind = "Payment exception", Shop = ShopName(t.ShopId), Reference = reference,
                Detail = t.Note ?? string.Empty, Amount = t.Amount, At = paidAt, BusinessDate = Day(paidAt),
                Link = $"/daybook?shopId={t.ShopId}&date={Day(paidAt):yyyy-MM-dd}",
            });
        }

        // Deliveries not done.
        var old = DateTime.UtcNow.AddDays(-OldDeliveryDays);
        var deliveries = await _db.DeliveryTasks.AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.State == DeliveryTaskState.Pending && (t.FailedAttempts > 0 || t.CreatedAt < old)
                        && (ids.Contains(t.IssuingShopId) || ids.Contains(t.SupplyingShopId)))
            .ToListAsync(ct);
        list.AddRange(deliveries.Select(t => new ExceptionItem
        {
            Kind = "Delivery not done", Shop = ShopName(t.SupplyingShopId), Reference = $"{t.TaskNumber} · bill {t.InvoiceNumber}",
            Detail = t.FailedAttempts > 0 ? $"{t.FailedAttempts} failed attempt(s): {t.LastFailureReason}" : $"Pending since {t.CreatedAt:yyyy-MM-dd}",
            At = t.LastFailedAt ?? t.CreatedAt, Link = "/deliveries",
        }));

        // Stock below zero at a place.
        var negative = await (
            from l in _db.LocationStocks
            join v in _db.ProductVariants on l.ProductVariantId equals v.Id
            where l.TenantId == tenantId && l.QuantityOnHand < 0 && ids.Contains(l.ShopId)
            select new { l.ShopId, l.LocationKind, l.LocationId, l.QuantityOnHand, l.LastUpdatedAt, v.Sku, Name = v.Product.Name }
        ).AsNoTracking().ToListAsync(ct);
        list.AddRange(negative.Select(n => new ExceptionItem
        {
            Kind = "Stock below zero", Shop = ShopName(n.ShopId), Reference = $"{n.Name} ({n.Sku})",
            Detail = n.LocationKind == StockLocationKind.Godown ? "At a godown of this shop" : "At the shop", Amount = n.QuantityOnHand,
            At = n.LastUpdatedAt, Link = $"/stock/by-place?place={n.LocationKind}:{n.LocationId}&q={Uri.EscapeDataString(n.Sku)}",
        }));

        // Stock counts waiting for approval.
        var counts = await _db.StockCounts.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.Status == StockCountStatus.Submitted && ids.Contains(c.ShopId)).ToListAsync(ct);
        list.AddRange(counts.Select(c => new ExceptionItem
        {
            Kind = "Stock count to approve", Shop = ShopName(c.ShopId), Reference = c.CountNumber, Detail = c.Note ?? string.Empty,
            At = c.SubmittedAt, Link = "/stock/counts",
        }));

        // Refunds with an unknown or failed result.
        var refunds = await (
            from r in _db.RefundReservations
            join i in _db.SaleReturnItems on r.SaleReturnItemId equals i.Id
            join sr in _db.SaleReturns on i.SaleReturnId equals sr.Id
            where r.TenantId == tenantId && (r.State == RefundReservationState.Unknown || r.State == RefundReservationState.Failed)
                  && sr.ShopId != null && ids.Contains(sr.ShopId.Value)
            select new { r.State, r.ReservedAmount, r.ReservedAt, sr.Id, sr.ShopId }
        ).AsNoTracking().ToListAsync(ct);
        list.AddRange(refunds.Select(r => new ExceptionItem
        {
            Kind = r.State == RefundReservationState.Unknown ? "Refund result unknown" : "Refund failed", Shop = ShopName(r.ShopId),
            Reference = "Return " + r.Id.ToString("N")[..8], Amount = r.ReservedAmount, At = r.ReservedAt, Link = $"/returns/{r.Id}",
        }));

        // Customers above their approved credit limit (customers belong to the whole group).
        if (request.ShopId is null)
        {
            var limits = (await _db.CreditLimitApprovals.AsNoTracking()
                    .Where(a => a.TenantId == tenantId && a.State == CreditLimitApprovalState.Approved && a.ApprovedAmount != null)
                    .Select(a => new { a.CustomerId, a.ApprovedAmount, a.ApprovedAt }).ToListAsync(ct))
                .GroupBy(a => a.CustomerId).Select(g => g.OrderByDescending(a => a.ApprovedAt).First()).ToList();
            var customerIds = limits.Select(l => l.CustomerId).ToList();
            var balances = await _db.CustomerLedgers.AsNoTracking()
                .Where(l => l.TenantId == tenantId && customerIds.Contains(l.CustomerId) && l.State == CustomerLedgerState.Posted)
                .GroupBy(l => l.CustomerId).Select(g => new { CustomerId = g.Key, Balance = g.Sum(x => x.AmountDelta) }).ToListAsync(ct);
            var names = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
            foreach (var l in limits)
            {
                var balance = balances.FirstOrDefault(b => b.CustomerId == l.CustomerId)?.Balance ?? 0m;
                if (balance > l.ApprovedAmount!.Value)
                    list.Add(new ExceptionItem
                    {
                        Kind = "Customer over credit limit", Shop = "All shops", Reference = names.GetValueOrDefault(l.CustomerId, "Customer"),
                        Detail = $"Owes {balance:0.00}, limit {l.ApprovedAmount.Value:0.00}", Amount = balance - l.ApprovedAmount.Value,
                        At = l.ApprovedAt ?? DateTime.UtcNow, Link = $"/customers/{l.CustomerId}",
                    });
            }
        }

        foreach (var item in list.Where(i => i.BusinessDate == default)) item.BusinessDate = Day(item.At);
        return Result<List<ExceptionItem>>.Success(list.OrderByDescending(x => x.At).ToList());
    }
}
