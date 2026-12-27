using System.Linq.Expressions;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Inventory;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Entities.Returns;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Reports.Business;

// ---------------------------------------------------------------------------------------------------------------
// W5 slice 2 (W5-02; NR-20; ADM-14, OPS-17): business reports with shop / legal entity / whole-group scope.
//   - Read only posted records: sales with an invoice and not voided; returns that are not Pending; supplier
//     bills that were posted and not voided; stock as it is now in each place.
//   - Every record belongs to exactly one shop (a sale or return to its shop, a return with no shop to its bill's
//     shop, a supplier bill to the shop of its "bill posted" ledger row, a stock row to its place's shop; a record
//     made before shops were used belongs to the main shop). So shop totals add up to the entity and the group,
//     and nothing is counted twice.
//   - The date basis is stated in every answer: sales by invoice date, returns by return date (India time),
//     purchases by the supplier's bill date, stock as of now.
//   - Owner (and super admin): any shop, entity or the whole group. Manager: only the shops granted to them; a
//     group or entity view then covers only those shops and says so. Cashier: no reports.
//   - Cost and margin only for users who may see cost (the existing C4 rule); otherwise they are left out.
//   - Bounded: date range limits, totals computed in the database, at most 100 ranked rows, 50 documents a page.
//   - Ranking metric for "fast movers" is chosen on the screen (quantity or value). The customer has not
//     approved a metric (DEC-09); nothing here is a customer formula.
// ---------------------------------------------------------------------------------------------------------------

public static class BusinessReportErrors
{
    public const string Forbidden = "report_forbidden";
    public const string Invalid = "report_invalid";
}

public enum ReportScopeKind
{
    Shop = 1,
    Entity = 2,
    Group = 3,
}

public class ReportScopeQuery
{
    public ReportScopeKind Scope { get; set; } = ReportScopeKind.Group;
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
}

public class ReportShop
{
    public Guid ShopId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid LegalEntityId { get; set; }
    public string EntityName { get; set; } = string.Empty;
    public bool IsMain { get; set; }
}

public class ReportScopeInfo
{
    public string Scope { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public List<ReportShop> Shops { get; set; } = new();
    /// <summary>True when a manager's group or entity view leaves out shops they are not granted.</summary>
    public bool OnlyYourShops { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public string DateBasis { get; set; } = string.Empty;
    public bool CostShown { get; set; }
    public List<string> Notes { get; set; } = new();
}

internal sealed class ResolvedScope
{
    public bool Everything { get; init; }
    public List<Guid> ShopIds { get; init; } = new();
    public bool IncludeUnassigned { get; init; }
    public bool CostVisible { get; init; }
    public ReportScopeInfo Info { get; init; } = new();
    public DateTime FromUtc { get; init; }
    public DateTime ToUtcExclusive { get; init; }
}

internal static class ReportScopes
{
    public const int MaxRangeDays = 366;
    public static readonly TimeSpan IndiaOffset = TimeSpan.FromMinutes(330);

    public static DateTime IndiaDayStartUtc(DateOnly day) =>
        DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue) - IndiaOffset, DateTimeKind.Utc);

    public static DateOnly IndiaDate(DateTime utc) => DateOnly.FromDateTime(utc + IndiaOffset);

    public static async Task<(ResolvedScope? Scope, string? Error, string? Code)> ResolveAsync(
        IAppDbContext db, Guid tenantId, ICurrentUserContext user, ReportScopeQuery q, int maxDays, string dateBasis,
        CancellationToken ct)
    {
        if (!RoleNames.IsManagerOrAbove(user.Role))
            return (null, "Reports are for an owner or a manager.", BusinessReportErrors.Forbidden);
        if (q.From == default || q.To == default)
            return (null, "Choose a from date and a to date.", BusinessReportErrors.Invalid);
        if (q.From > q.To)
            return (null, "The from date must not be after the to date.", BusinessReportErrors.Invalid);
        if (q.To.DayNumber - q.From.DayNumber + 1 > maxDays)
            return (null, $"Choose at most {maxDays} days.", BusinessReportErrors.Invalid);

        var shops = await db.Shops.AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .OrderBy(s => s.Code).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.Code, s.Name, s.LegalEntityId })
            .ToListAsync(ct);
        var entityNames = await db.LegalEntities.AsNoTracking()
            .Where(e => e.TenantId == tenantId)
            .ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var visible = await ShopScopeService.VisibleShopIdsAsync(db, tenantId, user.UserId, user.Role, ct);
        var groupWide = visible is null;
        var main = await FinanceBooks.MainAsync(db, tenantId, ct);

        var chosen = shops;
        var everything = false;
        var onlyYours = false;
        string label;
        switch (q.Scope)
        {
            case ReportScopeKind.Shop:
            {
                if (q.ShopId is not Guid sid) return (null, "Choose a shop.", BusinessReportErrors.Invalid);
                var shop = shops.FirstOrDefault(s => s.Id == sid);
                if (shop is null) return (null, "That shop is not in this business.", BusinessReportErrors.Invalid);
                if (!groupWide && !visible!.Contains(sid))
                    return (null, "You cannot see that shop.", BusinessReportErrors.Forbidden);
                chosen = shops.Where(s => s.Id == sid).ToList();
                label = $"Shop {shop.Code} · {shop.Name}";
                break;
            }
            case ReportScopeKind.Entity:
            {
                if (q.LegalEntityId is not Guid eid || !entityNames.TryGetValue(eid, out var entityName))
                    return (null, "Choose a legal entity of this business.", BusinessReportErrors.Invalid);
                var ofEntity = shops.Where(s => s.LegalEntityId == eid).ToList();
                chosen = groupWide ? ofEntity : ofEntity.Where(s => visible!.Contains(s.Id)).ToList();
                if (!groupWide && chosen.Count == 0)
                    return (null, "You cannot see any shop of that entity.", BusinessReportErrors.Forbidden);
                onlyYours = chosen.Count < ofEntity.Count;
                label = $"Entity {entityName}";
                break;
            }
            default:
            {
                chosen = groupWide ? shops : shops.Where(s => visible!.Contains(s.Id)).ToList();
                if (!groupWide && chosen.Count == 0)
                    return (null, "You have no shop to report on.", BusinessReportErrors.Forbidden);
                everything = groupWide;
                onlyYours = chosen.Count < shops.Count;
                label = "Whole group";
                break;
            }
        }

        // A record made before shops were used (no shop on it) belongs to the main shop; with no shops at all,
        // the business is a single store and every record is included.
        var includeUnassigned = shops.Count == 0 || (main.ShopId is Guid m && chosen.Any(s => s.Id == m));
        var costVisible = await ShopScopeService.CanViewCostAsync(db, tenantId, user.UserId, user.Role, ct);

        var info = new ReportScopeInfo
        {
            Scope = q.Scope.ToString(),
            Label = label,
            Shops = chosen.Select(s => new ReportShop
            {
                ShopId = s.Id, Code = s.Code, Name = s.Name, LegalEntityId = s.LegalEntityId,
                EntityName = entityNames.TryGetValue(s.LegalEntityId, out var n) ? n : string.Empty,
                IsMain = main.ShopId == s.Id,
            }).ToList(),
            OnlyYourShops = onlyYours,
            From = q.From,
            To = q.To,
            DateBasis = dateBasis,
            CostShown = costVisible,
        };
        if (onlyYours) info.Notes.Add("Only the shops you are granted are included.");
        if (includeUnassigned && shops.Count > 0) info.Notes.Add("Records made before shops were set up count in the main shop.");
        info.Notes.Add("Each record counts once, in its own shop; shop totals add up to the entity and the group.");

        return (new ResolvedScope
        {
            Everything = everything || shops.Count == 0,
            ShopIds = chosen.Select(s => s.Id).ToList(),
            IncludeUnassigned = includeUnassigned,
            CostVisible = costVisible,
            Info = info,
            FromUtc = IndiaDayStartUtc(q.From),
            ToUtcExclusive = IndiaDayStartUtc(q.To.AddDays(1)),
        }, null, null);
    }

    // ── Scope filters (each record to exactly one shop) ──────────────────────────────────────────────────────

    public static IQueryable<Sale> Sales(IAppDbContext db, Guid tenantId, ResolvedScope sc, DateOnly from, DateOnly to)
    {
        var q = db.Sales.AsNoTracking().Where(s => s.TenantId == tenantId && s.VoidedAt == null && s.Invoice != null
                                                  && s.Invoice.InvoiceDate >= from && s.Invoice.InvoiceDate <= to);
        if (sc.Everything) return q;
        var ids = sc.ShopIds;
        var unassigned = sc.IncludeUnassigned;
        return q.Where(s => (s.ShopId != null && ids.Contains(s.ShopId.Value)) || (unassigned && s.ShopId == null));
    }

    public static IQueryable<SaleReturn> Returns(IAppDbContext db, Guid tenantId, ResolvedScope sc)
    {
        var fromUtc = sc.FromUtc;
        var toUtc = sc.ToUtcExclusive;
        var q = db.SaleReturns.AsNoTracking().Where(r => r.TenantId == tenantId && r.Status != ReturnStatus.Pending
                                                         && r.ReturnDate >= fromUtc && r.ReturnDate < toUtc);
        if (sc.Everything) return q;
        var ids = sc.ShopIds;
        var unassigned = sc.IncludeUnassigned;
        return q.Where(r => (r.ShopId != null && ids.Contains(r.ShopId.Value))
                            || (r.ShopId == null && r.OriginalSale.ShopId != null && ids.Contains(r.OriginalSale.ShopId.Value))
                            || (unassigned && r.ShopId == null && r.OriginalSale.ShopId == null));
    }

    public static IQueryable<SupplierBill> Bills(IAppDbContext db, Guid tenantId, ResolvedScope sc, DateOnly from, DateOnly to)
    {
        var q = db.SupplierBills.AsNoTracking().Where(b => b.TenantId == tenantId && b.PostedAt != null && b.VoidedAt == null
                                                          && b.State != SupplierBillState.Draft && b.State != SupplierBillState.Voided
                                                          && b.BillDate >= from && b.BillDate <= to
                                                          // W6-C04: an opening supplier due (W6-1a) is a balance brought forward, not a purchase
                                                          && !(b.PurchaseOrderId == null && b.BillNumber.StartsWith(BoutiquePOS.Application.Features.OpeningData.OpeningSupplierDues.Prefix) && !b.Lines.Any()));
        if (sc.Everything) return q;
        var ids = sc.ShopIds;
        var unassigned = sc.IncludeUnassigned;
        var ledger = db.SupplierLedgers.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.MovementType == SupplierLedgerMovementType.BillPosted);
        return q.Where(b => ledger.Any(l => l.ReferenceId == b.Id && l.ShopId != null && ids.Contains(l.ShopId.Value))
                            || (unassigned && !ledger.Any(l => l.ReferenceId == b.Id && l.ShopId != null)));
    }

    public static IQueryable<LocationStock> Stock(IAppDbContext db, Guid tenantId, ResolvedScope sc)
    {
        var q = db.LocationStocks.AsNoTracking().Where(l => l.TenantId == tenantId);
        if (sc.Everything) return q;
        var ids = sc.ShopIds;
        return q.Where(l => ids.Contains(l.ShopId));
    }

}

// =================================================================================================================
// Summary: sales, returns and purchases per day or month
// =================================================================================================================

public class BusinessSummaryRow
{
    public string Period { get; set; } = string.Empty;
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public int Bills { get; set; }
    public decimal SalesTaxable { get; set; }
    public decimal SalesGst { get; set; }
    public decimal SalesTotal { get; set; }
    public int Returns { get; set; }
    public decimal ReturnsTaxable { get; set; }
    public decimal ReturnsRefund { get; set; }
    public decimal NetTaxable { get; set; }
    public int PurchaseBills { get; set; }
    public decimal PurchaseSubTotal { get; set; }
    public decimal PurchaseTax { get; set; }
    public decimal PurchaseTotal { get; set; }
}

public class BusinessSummary
{
    public ReportScopeInfo ScopeInfo { get; set; } = new();
    public string Period { get; set; } = "day";
    public List<BusinessSummaryRow> Rows { get; set; } = new();
    public BusinessSummaryRow Total { get; set; } = new();
}

public class GetBusinessSummary_Query : ReportScopeQuery, IRequest<Result<BusinessSummary>>
{
    /// <summary>"day" (at most 62 days) or "month" (at most 366 days).</summary>
    public string Period { get; set; } = "day";
}

public class ReturnDayRow
{
    public DateOnly Day { get; set; }
    public int Count { get; set; }
    public decimal Refund { get; set; }
    public decimal Taxable { get; set; }
}

public class GetBusinessSummary_Handler : IRequestHandler<GetBusinessSummary_Query, Result<BusinessSummary>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetBusinessSummary_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<BusinessSummary>> Handle(GetBusinessSummary_Query q, CancellationToken ct)
    {
        var monthly = string.Equals(q.Period, "month", StringComparison.OrdinalIgnoreCase);
        var tenantId = _tenant.TenantId;
        var (sc, error, code) = await ReportScopes.ResolveAsync(_db, tenantId, _user, q, monthly ? ReportScopes.MaxRangeDays : 62,
            "Sales by invoice date; returns by return date (India time); purchases by the supplier's bill date.", ct);
        if (sc is null) return Result<BusinessSummary>.Failure(error!, code!);

        var sales = await ReportScopes.Sales(_db, tenantId, sc, q.From, q.To)
            .GroupBy(s => s.Invoice!.InvoiceDate)
            .Select(g => new { Day = g.Key, Count = g.Count(), Taxable = g.Sum(x => x.TaxableTotal), Gst = g.Sum(x => x.GstTotal), Total = g.Sum(x => x.GrandTotal) })
            .ToListAsync(ct);

        var purchases = await ReportScopes.Bills(_db, tenantId, sc, q.From, q.To)
            .GroupBy(b => b.BillDate)
            .Select(g => new { Day = g.Key, Count = g.Count(), Sub = g.Sum(x => x.SubTotal), Tax = g.Sum(x => x.TaxTotal), Total = g.Sum(x => x.GrandTotal) })
            .ToListAsync(ct);

        // Returns grouped by their India date in the database (the same rows as ReportScopes.Returns).
        var everything = sc.Everything;
        var ids = sc.ShopIds.ToArray();
        var unassigned = sc.IncludeUnassigned;
        var fromUtc = sc.FromUtc;
        var toUtc = sc.ToUtcExclusive;
        var returns = await _db.Database.SqlQuery<ReturnDayRow>($@"
            SELECT (r.""ReturnDate"" AT TIME ZONE 'Asia/Kolkata')::date AS ""Day"",
                   count(*)::int AS ""Count"",
                   COALESCE(sum(r.""TotalRefundableAmount""), 0) AS ""Refund"",
                   COALESCE(sum(t.""Taxable""), 0) AS ""Taxable""
            FROM ""SaleReturns"" r
            JOIN sales s ON s.""Id"" = r.""OriginalSaleId""
            LEFT JOIN LATERAL (
                SELECT COALESCE(sum(COALESCE(i.""TaxableAmountSnapshot"",
                           CASE WHEN si.""Quantity"" = 0 THEN 0 ELSE si.""TaxableAmount"" * i.""ReturnQuantity"" / si.""Quantity"" END)), 0) AS ""Taxable""
                FROM ""SaleReturnItems"" i
                JOIN sale_items si ON si.""Id"" = i.""OriginalSaleItemId""
                WHERE i.""SaleReturnId"" = r.""Id"") t ON true
            WHERE r.""TenantId"" = {tenantId} AND r.""Status"" <> 'Pending'
              AND r.""ReturnDate"" >= {fromUtc} AND r.""ReturnDate"" < {toUtc}
              AND ({everything}
                   OR COALESCE(r.""ShopId"", s.""ShopId"") = ANY({ids})
                   OR ({unassigned} AND r.""ShopId"" IS NULL AND s.""ShopId"" IS NULL))
            GROUP BY 1").ToListAsync(ct);

        var buckets = new List<(string Label, DateOnly Start, DateOnly End)>();
        if (monthly)
        {
            var cursor = new DateOnly(q.From.Year, q.From.Month, 1);
            while (cursor <= q.To)
            {
                var end = cursor.AddMonths(1).AddDays(-1);
                buckets.Add((cursor.ToString("MMM yyyy"), cursor < q.From ? q.From : cursor, end > q.To ? q.To : end));
                cursor = cursor.AddMonths(1);
            }
        }
        else
        {
            for (var d = q.From; d <= q.To; d = d.AddDays(1)) buckets.Add((d.ToString("yyyy-MM-dd"), d, d));
        }

        var rows = new List<BusinessSummaryRow>();
        foreach (var (label, start, end) in buckets)
        {
            var s = sales.Where(x => x.Day >= start && x.Day <= end).ToList();
            var r = returns.Where(x => x.Day >= start && x.Day <= end).ToList();
            var p = purchases.Where(x => x.Day >= start && x.Day <= end).ToList();
            if (s.Count == 0 && r.Count == 0 && p.Count == 0) continue;
            var row = new BusinessSummaryRow
            {
                Period = label, Start = start, End = end,
                Bills = s.Sum(x => x.Count), SalesTaxable = s.Sum(x => x.Taxable), SalesGst = s.Sum(x => x.Gst), SalesTotal = s.Sum(x => x.Total),
                Returns = r.Sum(x => x.Count), ReturnsTaxable = r.Sum(x => x.Taxable), ReturnsRefund = r.Sum(x => x.Refund),
                PurchaseBills = p.Sum(x => x.Count), PurchaseSubTotal = p.Sum(x => x.Sub), PurchaseTax = p.Sum(x => x.Tax), PurchaseTotal = p.Sum(x => x.Total),
            };
            row.NetTaxable = row.SalesTaxable - row.ReturnsTaxable;
            rows.Add(row);
        }

        var total = new BusinessSummaryRow
        {
            Period = "Total", Start = q.From, End = q.To,
            Bills = rows.Sum(x => x.Bills), SalesTaxable = rows.Sum(x => x.SalesTaxable), SalesGst = rows.Sum(x => x.SalesGst), SalesTotal = rows.Sum(x => x.SalesTotal),
            Returns = rows.Sum(x => x.Returns), ReturnsTaxable = rows.Sum(x => x.ReturnsTaxable), ReturnsRefund = rows.Sum(x => x.ReturnsRefund),
            PurchaseBills = rows.Sum(x => x.PurchaseBills), PurchaseSubTotal = rows.Sum(x => x.PurchaseSubTotal), PurchaseTax = rows.Sum(x => x.PurchaseTax), PurchaseTotal = rows.Sum(x => x.PurchaseTotal),
        };
        total.NetTaxable = total.SalesTaxable - total.ReturnsTaxable;

        sc.Info.Notes.Add("Voided bills and pending returns are left out. A return counts on its own date, even for a bill of an earlier period.");
        return Result<BusinessSummary>.Success(new BusinessSummary { ScopeInfo = sc.Info, Period = monthly ? "month" : "day", Rows = rows, Total = total });
    }
}

// =================================================================================================================
// Items: net sales by brand, category or product (fast movers), with margin from the posted cost snapshots
// =================================================================================================================

public class ItemReportRow
{
    /// <summary>Brand, category or product id; null for "no brand".</summary>
    public Guid? Key { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public int Bills { get; set; }
    public decimal SoldQuantity { get; set; }
    public decimal ReturnedQuantity { get; set; }
    public decimal NetQuantity { get; set; }
    public decimal SoldTaxable { get; set; }
    public decimal ReturnedTaxable { get; set; }
    public decimal NetTaxable { get; set; }
    /// <summary>Null when the user may not see cost.</summary>
    public decimal? NetCost { get; set; }
    public decimal? Margin { get; set; }
    public decimal? MarginPercent { get; set; }
    /// <summary>Sold or returned lines with no cost snapshot; margin leaves them out.</summary>
    public int LinesWithoutCost { get; set; }
}

public class ItemReport
{
    public ReportScopeInfo ScopeInfo { get; set; } = new();
    public string Dimension { get; set; } = string.Empty;
    public string SortBy { get; set; } = string.Empty;
    public int Top { get; set; }
    public int TotalRows { get; set; }
    public List<ItemReportRow> Rows { get; set; } = new();
    public ItemReportRow Total { get; set; } = new();
}

public class GetItemReport_Query : ReportScopeQuery, IRequest<Result<ItemReport>>
{
    /// <summary>"brand", "category" or "product".</summary>
    public string Dimension { get; set; } = "brand";
    /// <summary>"quantity", "value" or "margin" (margin needs cost access).</summary>
    public string SortBy { get; set; } = "value";
    public int Top { get; set; } = 20;
}

internal sealed class ItemAgg
{
    public Guid? Key { get; set; }
    public int Bills { get; set; }
    public decimal Quantity { get; set; }
    public decimal Taxable { get; set; }
    public decimal CostedTaxable { get; set; }
    public decimal Cost { get; set; }
    public int NoCost { get; set; }
}

public class GetItemReport_Handler : IRequestHandler<GetItemReport_Query, Result<ItemReport>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetItemReport_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<ItemReport>> Handle(GetItemReport_Query q, CancellationToken ct)
    {
        var dimension = (q.Dimension ?? "").Trim().ToLowerInvariant();
        var sortBy = (q.SortBy ?? "").Trim().ToLowerInvariant();
        if (dimension is not ("brand" or "category" or "product"))
            return Result<ItemReport>.Failure("Choose brand, category or product.", BusinessReportErrors.Invalid);
        if (sortBy is not ("quantity" or "value" or "margin"))
            return Result<ItemReport>.Failure("Sort by quantity, value or margin.", BusinessReportErrors.Invalid);
        if (q.Top < 1 || q.Top > 100)
            return Result<ItemReport>.Failure("Show between 1 and 100 rows.", BusinessReportErrors.Invalid);

        var tenantId = _tenant.TenantId;
        var (sc, error, code) = await ReportScopes.ResolveAsync(_db, tenantId, _user, q, ReportScopes.MaxRangeDays,
            "Sales by invoice date; returns by return date (India time). Quantities in each item's base unit; values before GST.", ct);
        if (sc is null) return Result<ItemReport>.Failure(error!, code!);
        if (sortBy == "margin" && !sc.CostVisible)
            return Result<ItemReport>.Failure("You cannot see cost, so you cannot sort by margin.", BusinessReportErrors.Forbidden);

        var saleIds = ReportScopes.Sales(_db, tenantId, sc, q.From, q.To).Select(s => s.Id);
        var lines = _db.SaleItems.AsNoTracking().Where(i => i.TenantId == tenantId && saleIds.Contains(i.SaleId));
        var returnIds = ReportScopes.Returns(_db, tenantId, sc).Select(r => r.Id);
        var returnLines = _db.SaleReturnItems.AsNoTracking().Where(i => i.TenantId == tenantId && returnIds.Contains(i.SaleReturnId));

        List<ItemAgg> sold, returned;
        switch (dimension)
        {
            case "brand":
                sold = await SoldBy(lines, i => i.ProductVariant.Product.BrandId, ct);
                returned = await ReturnedBy(returnLines, i => i.OriginalSaleItem.ProductVariant.Product.BrandId, ct);
                break;
            case "category":
                sold = await SoldBy(lines, i => (Guid?)i.ProductVariant.Product.CategoryId, ct);
                returned = await ReturnedBy(returnLines, i => (Guid?)i.OriginalSaleItem.ProductVariant.Product.CategoryId, ct);
                break;
            default:
                sold = await SoldBy(lines, i => (Guid?)i.ProductVariant.ProductId, ct);
                returned = await ReturnedBy(returnLines, i => (Guid?)i.OriginalSaleItem.ProductVariant.ProductId, ct);
                break;
        }

        var keys = sold.Select(x => x.Key).Union(returned.Select(x => x.Key)).ToList();
        var nonNull = keys.Where(k => k is not null).Select(k => k!.Value).ToList();
        Dictionary<Guid, (string Name, string? Code)> names = dimension switch
        {
            "brand" => (await _db.Brands.AsNoTracking().Where(b => b.TenantId == tenantId && nonNull.Contains(b.Id)).Select(b => new { b.Id, b.Name }).ToListAsync(ct))
                .ToDictionary(x => x.Id, x => (x.Name, (string?)null)),
            "category" => (await _db.Categories.AsNoTracking().Where(c => c.TenantId == tenantId && nonNull.Contains(c.Id)).Select(c => new { c.Id, c.Name }).ToListAsync(ct))
                .ToDictionary(x => x.Id, x => (x.Name, (string?)null)),
            _ => (await _db.Products.AsNoTracking().Where(p => p.TenantId == tenantId && nonNull.Contains(p.Id)).Select(p => new { p.Id, p.Name, p.ProductCode }).ToListAsync(ct))
                .ToDictionary(x => x.Id, x => (x.Name, (string?)x.ProductCode)),
        };

        var rows = keys.Select(k =>
        {
            var s = sold.FirstOrDefault(x => x.Key == k) ?? new ItemAgg { Key = k };
            var r = returned.FirstOrDefault(x => x.Key == k) ?? new ItemAgg { Key = k };
            var (name, itemCode) = k is Guid id && names.TryGetValue(id, out var n) ? n : (k is null ? "(no brand)" : "(unknown)", (string?)null);
            return Build(k, name, itemCode, s, r, sc.CostVisible);
        }).ToList();

        var totalSold = new ItemAgg { Bills = await saleIds.CountAsync(ct), Quantity = sold.Sum(x => x.Quantity), Taxable = sold.Sum(x => x.Taxable), CostedTaxable = sold.Sum(x => x.CostedTaxable), Cost = sold.Sum(x => x.Cost), NoCost = sold.Sum(x => x.NoCost) };
        var totalReturned = new ItemAgg { Quantity = returned.Sum(x => x.Quantity), Taxable = returned.Sum(x => x.Taxable), CostedTaxable = returned.Sum(x => x.CostedTaxable), Cost = returned.Sum(x => x.Cost), NoCost = returned.Sum(x => x.NoCost) };
        var total = Build(null, "Total", null, totalSold, totalReturned, sc.CostVisible);

        IOrderedEnumerable<ItemReportRow> ordered = sortBy switch
        {
            "quantity" => rows.OrderByDescending(x => x.NetQuantity),
            "margin" => rows.OrderByDescending(x => x.Margin ?? decimal.MinValue),
            _ => rows.OrderByDescending(x => x.NetTaxable),
        };
        ordered = ordered.ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase);

        if (dimension == "product")
            sc.Info.Notes.Add("Ranking metric (quantity or value) is chosen here; the customer has not approved one (DEC-09).");
        if (!sc.CostVisible)
            sc.Info.Notes.Add("Cost and margin are hidden: you are not allowed to see cost.");
        else
            sc.Info.Notes.Add("Margin = value before GST minus the cost saved on each bill line when it was posted; lines with no saved cost are left out of margin.");

        return Result<ItemReport>.Success(new ItemReport
        {
            ScopeInfo = sc.Info, Dimension = dimension, SortBy = sortBy, Top = q.Top,
            TotalRows = rows.Count, Rows = ordered.Take(q.Top).ToList(), Total = total,
        });
    }

    private static ItemReportRow Build(Guid? key, string name, string? itemCode, ItemAgg s, ItemAgg r, bool cost)
    {
        var row = new ItemReportRow
        {
            Key = key, Name = name, Code = itemCode, Bills = s.Bills,
            SoldQuantity = s.Quantity, ReturnedQuantity = r.Quantity, NetQuantity = s.Quantity - r.Quantity,
            SoldTaxable = s.Taxable, ReturnedTaxable = r.Taxable, NetTaxable = s.Taxable - r.Taxable,
            LinesWithoutCost = s.NoCost + r.NoCost,
        };
        if (cost)
        {
            var costedTaxable = s.CostedTaxable - r.CostedTaxable;
            row.NetCost = s.Cost - r.Cost;
            row.Margin = costedTaxable - row.NetCost;
            row.MarginPercent = costedTaxable == 0m ? null : Math.Round(row.Margin.Value * 100m / costedTaxable, 2);
        }
        return row;
    }

    private static Task<List<ItemAgg>> SoldBy(IQueryable<SaleItem> lines, Expression<Func<SaleItem, Guid?>> key, CancellationToken ct) =>
        lines.GroupBy(key).Select(g => new ItemAgg
        {
            Key = g.Key,
            Bills = g.Select(x => x.SaleId).Distinct().Count(),
            Quantity = g.Sum(x => x.Quantity),
            Taxable = g.Sum(x => x.TaxableAmount),
            CostedTaxable = g.Sum(x => x.UnitCostSnapshot != null ? x.TaxableAmount : 0m),
            Cost = g.Sum(x => x.UnitCostSnapshot != null ? x.UnitCostSnapshot.Value * x.Quantity : 0m),
            NoCost = g.Count(x => x.UnitCostSnapshot == null),
        }).ToListAsync(ct);

    private static async Task<List<ItemAgg>> ReturnedBy(IQueryable<SaleReturnItem> lines, Expression<Func<SaleReturnItem, Guid?>> key, CancellationToken ct)
    {
        // Each line's taxable value (its snapshot, else its share of the posted bill line) and cost, with the key.
        var keyed = lines.Select(Combine(key));
        return await keyed.GroupBy(x => x.Key).Select(g => new ItemAgg
        {
            Key = g.Key,
            Quantity = g.Sum(x => x.Quantity),
            Taxable = g.Sum(x => x.Taxable),
            CostedTaxable = g.Sum(x => x.UnitCost != null ? x.Taxable : 0m),
            Cost = g.Sum(x => x.UnitCost != null ? x.UnitCost.Value * x.Quantity : 0m),
            NoCost = g.Count(x => x.UnitCost == null),
        }).ToListAsync(ct);
    }

    internal sealed class ReturnFlat
    {
        public Guid? Key { get; set; }
        public decimal Quantity { get; set; }
        public decimal Taxable { get; set; }
        public decimal? UnitCost { get; set; }
    }

    /// <summary>i => new ReturnFlat { Key = key(i), Quantity = ..., Taxable = ..., UnitCost = ... } as one expression.</summary>
    private static Expression<Func<SaleReturnItem, ReturnFlat>> Combine(Expression<Func<SaleReturnItem, Guid?>> key)
    {
        Expression<Func<SaleReturnItem, Guid?, ReturnFlat>> body = (i, k) => new ReturnFlat
        {
            Key = k,
            Quantity = i.ReturnQuantity,
            Taxable = i.TaxableAmountSnapshot ?? (i.OriginalSaleItem.Quantity == 0m ? 0m
                : i.OriginalSaleItem.TaxableAmount * i.ReturnQuantity / i.OriginalSaleItem.Quantity),
            UnitCost = i.UnitCostSnapshot ?? i.OriginalSaleItem.UnitCostSnapshot,
        };
        var p = key.Parameters[0];
        var replaced = new ReplaceVisitor(body.Parameters[0], p).Visit(body.Body);
        replaced = new ReplaceVisitor(body.Parameters[1], key.Body).Visit(replaced);
        return Expression.Lambda<Func<SaleReturnItem, ReturnFlat>>(replaced, p);
    }

    private sealed class ReplaceVisitor : ExpressionVisitor
    {
        private readonly Expression _from;
        private readonly Expression _to;
        public ReplaceVisitor(Expression from, Expression to) { _from = from; _to = to; }
        public override Expression? Visit(Expression? node) => node == _from ? _to : base.Visit(node);
    }
}

// =================================================================================================================
// Purchases by supplier
// =================================================================================================================

public class PurchaseReportRow
{
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public int Bills { get; set; }
    public decimal SubTotal { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
}

public class PurchaseReport
{
    public ReportScopeInfo ScopeInfo { get; set; } = new();
    public int Top { get; set; }
    public int TotalRows { get; set; }
    public List<PurchaseReportRow> Rows { get; set; } = new();
    public PurchaseReportRow Total { get; set; } = new();
}

public class GetPurchaseReport_Query : ReportScopeQuery, IRequest<Result<PurchaseReport>>
{
    public int Top { get; set; } = 20;
}

public class GetPurchaseReport_Handler : IRequestHandler<GetPurchaseReport_Query, Result<PurchaseReport>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetPurchaseReport_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<PurchaseReport>> Handle(GetPurchaseReport_Query q, CancellationToken ct)
    {
        if (q.Top < 1 || q.Top > 100)
            return Result<PurchaseReport>.Failure("Show between 1 and 100 rows.", BusinessReportErrors.Invalid);
        var tenantId = _tenant.TenantId;
        var (sc, error, code) = await ReportScopes.ResolveAsync(_db, tenantId, _user, q, ReportScopes.MaxRangeDays,
            "Posted supplier bills by the supplier's bill date; amounts as posted.", ct);
        if (sc is null) return Result<PurchaseReport>.Failure(error!, code!);

        var agg = await ReportScopes.Bills(_db, tenantId, sc, q.From, q.To)
            .GroupBy(b => b.SupplierId)
            .Select(g => new { SupplierId = g.Key, Bills = g.Count(), Sub = g.Sum(x => x.SubTotal), Tax = g.Sum(x => x.TaxTotal), Total = g.Sum(x => x.GrandTotal) })
            .ToListAsync(ct);
        var supplierIds = agg.Select(a => a.SupplierId).ToList();
        var names = await _db.Suppliers.AsNoTracking().Where(s => s.TenantId == tenantId && supplierIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var rows = agg.Select(a => new PurchaseReportRow
        {
            SupplierId = a.SupplierId, SupplierName = names.TryGetValue(a.SupplierId, out var n) ? n : "(unknown)",
            Bills = a.Bills, SubTotal = a.Sub, Tax = a.Tax, Total = a.Total,
        }).OrderByDescending(r => r.Total).ThenBy(r => r.SupplierName, StringComparer.OrdinalIgnoreCase).ToList();

        sc.Info.Notes.Add("A bill belongs to the shop that received its goods. Purchase returns are not taken off here (see Supplier Payables).");
        return Result<PurchaseReport>.Success(new PurchaseReport
        {
            ScopeInfo = sc.Info, Top = q.Top, TotalRows = rows.Count, Rows = rows.Take(q.Top).ToList(),
            Total = new PurchaseReportRow { SupplierName = "Total", Bills = rows.Sum(r => r.Bills), SubTotal = rows.Sum(r => r.SubTotal), Tax = rows.Sum(r => r.Tax), Total = rows.Sum(r => r.Total) },
        });
    }
}

// =================================================================================================================
// Stock now, by place, brand or category
// =================================================================================================================

public class StockReportRow
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ShopCode { get; set; }
    public int Items { get; set; }
    public decimal Quantity { get; set; }
    public int ItemsBelowZero { get; set; }
    /// <summary>Quantity x today's average cost; null when the user may not see cost.</summary>
    public decimal? Value { get; set; }
}

public class StockReport
{
    public ReportScopeInfo ScopeInfo { get; set; } = new();
    public string Dimension { get; set; } = string.Empty;
    public int TotalRows { get; set; }
    public List<StockReportRow> Rows { get; set; } = new();
    public StockReportRow Total { get; set; } = new();
}

public class GetStockReport_Query : ReportScopeQuery, IRequest<Result<StockReport>>
{
    /// <summary>"place", "brand" or "category".</summary>
    public string Dimension { get; set; } = "place";
    public int Top { get; set; } = 100;
}

public class GetStockReport_Handler : IRequestHandler<GetStockReport_Query, Result<StockReport>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetStockReport_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<StockReport>> Handle(GetStockReport_Query q, CancellationToken ct)
    {
        var dimension = (q.Dimension ?? "").Trim().ToLowerInvariant();
        if (dimension is not ("place" or "brand" or "category"))
            return Result<StockReport>.Failure("Choose place, brand or category.", BusinessReportErrors.Invalid);
        if (q.Top < 1 || q.Top > 100)
            return Result<StockReport>.Failure("Show between 1 and 100 rows.", BusinessReportErrors.Invalid);
        // Stock is "now": the dates are not used, but the same scope check applies.
        var today = ReportScopes.IndiaDate(DateTime.UtcNow);
        q.From = today;
        q.To = today;
        var tenantId = _tenant.TenantId;
        var (sc, error, code) = await ReportScopes.ResolveAsync(_db, tenantId, _user, q, 1,
            "Stock as it is now in each place; value at today's average cost (not a historical value).", ct);
        if (sc is null) return Result<StockReport>.Failure(error!, code!);

        var stock = ReportScopes.Stock(_db, tenantId, sc);
        var costs = _db.InventoryStocks.AsNoTracking().Where(s => s.TenantId == tenantId);
        var joined = from l in stock
                     join c in costs on l.ProductVariantId equals c.ProductVariantId into cj
                     from c in cj.DefaultIfEmpty()
                     join v in _db.ProductVariants.AsNoTracking() on l.ProductVariantId equals v.Id
                     select new
                     {
                         l.LocationKind, l.LocationId, l.ShopId, l.QuantityOnHand,
                         Cost = c == null ? null : c.AverageCost,
                         v.Product.BrandId, v.Product.CategoryId,
                     };

        List<StockReportRow> rows;
        if (dimension == "place")
        {
            var agg = await joined.GroupBy(x => new { x.LocationKind, x.LocationId, x.ShopId })
                .Select(g => new
                {
                    g.Key.LocationKind, g.Key.LocationId, g.Key.ShopId,
                    Items = g.Count(x => x.QuantityOnHand != 0m), Qty = g.Sum(x => x.QuantityOnHand), Below = g.Count(x => x.QuantityOnHand < 0m),
                    Value = g.Sum(x => x.QuantityOnHand * (x.Cost ?? 0m)),
                }).ToListAsync(ct);
            var shopNames = await _db.Shops.AsNoTracking().Where(s => s.TenantId == tenantId).ToDictionaryAsync(s => s.Id, s => new { s.Code, s.Name }, ct);
            var godownNames = await _db.Godowns.AsNoTracking().Where(g => g.TenantId == tenantId).ToDictionaryAsync(g => g.Id, g => g.Name, ct);
            rows = agg.Select(a => new StockReportRow
            {
                Key = $"{a.LocationKind}:{a.LocationId}",
                Name = a.LocationKind == StockLocationKind.Shop
                    ? (shopNames.TryGetValue(a.LocationId, out var s) ? $"{s.Name} (shop floor)" : "(shop)")
                    : (godownNames.TryGetValue(a.LocationId, out var g) ? $"{g} (godown)" : "(godown)"),
                ShopCode = shopNames.TryGetValue(a.ShopId, out var owner) ? owner.Code : null,
                Items = a.Items, Quantity = a.Qty, ItemsBelowZero = a.Below, Value = sc.CostVisible ? a.Value : null,
            }).OrderBy(r => r.ShopCode).ThenBy(r => r.Name).ToList();
        }
        else
        {
            var byBrand = dimension == "brand";
            var agg = byBrand
                ? await joined.GroupBy(x => x.BrandId).Select(g => new { Key = g.Key, Items = g.Count(x => x.QuantityOnHand != 0m), Qty = g.Sum(x => x.QuantityOnHand), Below = g.Count(x => x.QuantityOnHand < 0m), Value = g.Sum(x => x.QuantityOnHand * (x.Cost ?? 0m)) }).ToListAsync(ct)
                : await joined.GroupBy(x => (Guid?)x.CategoryId).Select(g => new { Key = g.Key, Items = g.Count(x => x.QuantityOnHand != 0m), Qty = g.Sum(x => x.QuantityOnHand), Below = g.Count(x => x.QuantityOnHand < 0m), Value = g.Sum(x => x.QuantityOnHand * (x.Cost ?? 0m)) }).ToListAsync(ct);
            var names = byBrand
                ? await _db.Brands.AsNoTracking().Where(b => b.TenantId == tenantId).ToDictionaryAsync(b => b.Id, b => b.Name, ct)
                : await _db.Categories.AsNoTracking().Where(c => c.TenantId == tenantId).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
            rows = agg.Select(a => new StockReportRow
            {
                Key = a.Key?.ToString() ?? "none",
                Name = a.Key is Guid id && names.TryGetValue(id, out var n) ? n : (a.Key is null ? "(no brand)" : "(unknown)"),
                Items = a.Items, Quantity = a.Qty, ItemsBelowZero = a.Below, Value = sc.CostVisible ? a.Value : null,
            }).OrderByDescending(r => r.Quantity).ThenBy(r => r.Name).ToList();
        }

        sc.Info.Notes.Add("Each place's stock counts once; a transfer between shops moves it, it does not add it.");
        if (rows.Any(r => r.ItemsBelowZero > 0)) sc.Info.Notes.Add("Some items are below zero in a place; check the stock by place screen.");
        return Result<StockReport>.Success(new StockReport
        {
            ScopeInfo = sc.Info, Dimension = dimension, TotalRows = rows.Count, Rows = rows.Take(q.Top).ToList(),
            Total = new StockReportRow
            {
                Key = "total", Name = "Total", Items = rows.Sum(r => r.Items), Quantity = rows.Sum(r => r.Quantity),
                ItemsBelowZero = rows.Sum(r => r.ItemsBelowZero), Value = sc.CostVisible ? rows.Sum(r => r.Value ?? 0m) : null,
            },
        });
    }
}

// =================================================================================================================
// Drill-down: the posted documents behind a figure, 50 a page
// =================================================================================================================

public class ReportDocumentRow
{
    public string Kind { get; set; } = string.Empty;   // sale | return | purchase
    public Guid Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public Guid? ShopId { get; set; }
    public string? Party { get; set; }
    public decimal Taxable { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
}

public class ReportDocuments
{
    public ReportScopeInfo ScopeInfo { get; set; } = new();
    public string Kind { get; set; } = string.Empty;
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public List<ReportDocumentRow> Rows { get; set; } = new();
}

public class GetReportDocuments_Query : ReportScopeQuery, IRequest<Result<ReportDocuments>>
{
    public const int PageSize = 50;
    /// <summary>"sales", "returns" or "purchases".</summary>
    public string Kind { get; set; } = "sales";
    /// <summary>Guid.Empty means "no brand".</summary>
    public Guid? BrandId { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? ProductId { get; set; }
    public Guid? SupplierId { get; set; }
    public int Page { get; set; } = 1;
}

public class GetReportDocuments_Handler : IRequestHandler<GetReportDocuments_Query, Result<ReportDocuments>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetReportDocuments_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<ReportDocuments>> Handle(GetReportDocuments_Query q, CancellationToken ct)
    {
        var kind = (q.Kind ?? "").Trim().ToLowerInvariant();
        if (kind is not ("sales" or "returns" or "purchases"))
            return Result<ReportDocuments>.Failure("Choose sales, returns or purchases.", BusinessReportErrors.Invalid);
        if (q.Page < 1 || q.Page > 10000)
            return Result<ReportDocuments>.Failure("That page does not exist.", BusinessReportErrors.Invalid);
        var tenantId = _tenant.TenantId;
        var basis = kind switch
        {
            "sales" => "Posted bills by invoice date; voided bills left out.",
            "returns" => "Returns that are not pending, by return date (India time).",
            _ => "Posted supplier bills by the supplier's bill date.",
        };
        var (sc, error, code) = await ReportScopes.ResolveAsync(_db, tenantId, _user, q, ReportScopes.MaxRangeDays, basis, ct);
        if (sc is null) return Result<ReportDocuments>.Failure(error!, code!);
        var skip = (q.Page - 1) * GetReportDocuments_Query.PageSize;
        var take = GetReportDocuments_Query.PageSize;

        int total;
        List<ReportDocumentRow> rows;
        if (kind == "sales")
        {
            var sales = ReportScopes.Sales(_db, tenantId, sc, q.From, q.To);
            if (q.ProductId is Guid pid) sales = sales.Where(s => s.Items.Any(i => i.ProductVariant.ProductId == pid));
            if (q.CategoryId is Guid cid) sales = sales.Where(s => s.Items.Any(i => i.ProductVariant.Product.CategoryId == cid));
            if (q.BrandId is Guid bid)
                sales = bid == Guid.Empty
                    ? sales.Where(s => s.Items.Any(i => i.ProductVariant.Product.BrandId == null))
                    : sales.Where(s => s.Items.Any(i => i.ProductVariant.Product.BrandId == bid));
            total = await sales.CountAsync(ct);
            rows = await sales.OrderByDescending(s => s.Invoice!.InvoiceDate).ThenByDescending(s => s.Invoice!.InvoiceNumber)
                .Skip(skip).Take(take)
                .Select(s => new ReportDocumentRow
                {
                    Kind = "sale", Id = s.Id, Number = s.Invoice!.InvoiceNumber, Date = s.Invoice.InvoiceDate, ShopId = s.ShopId,
                    Party = s.Invoice.CustomerNameSnapshot ?? s.CustomerReference,
                    Taxable = s.TaxableTotal, Tax = s.GstTotal, Total = s.GrandTotal,
                }).ToListAsync(ct);
        }
        else if (kind == "returns")
        {
            var returns = ReportScopes.Returns(_db, tenantId, sc);
            if (q.ProductId is Guid pid) returns = returns.Where(r => r.Items.Any(i => i.OriginalSaleItem.ProductVariant.ProductId == pid));
            if (q.CategoryId is Guid cid) returns = returns.Where(r => r.Items.Any(i => i.OriginalSaleItem.ProductVariant.Product.CategoryId == cid));
            if (q.BrandId is Guid bid)
                returns = bid == Guid.Empty
                    ? returns.Where(r => r.Items.Any(i => i.OriginalSaleItem.ProductVariant.Product.BrandId == null))
                    : returns.Where(r => r.Items.Any(i => i.OriginalSaleItem.ProductVariant.Product.BrandId == bid));
            total = await returns.CountAsync(ct);
            var page = await returns.OrderByDescending(r => r.ReturnDate).ThenByDescending(r => r.Id)
                .Skip(skip).Take(take)
                .Select(r => new
                {
                    r.Id, r.ReturnDate, ShopId = r.ShopId ?? r.OriginalSale.ShopId,
                    Number = r.OriginalSale.Invoice != null ? r.OriginalSale.Invoice.InvoiceNumber : "",
                    Party = r.OriginalSale.Invoice != null ? r.OriginalSale.Invoice.CustomerNameSnapshot : null,
                    Taxable = r.Items.Sum(i => i.TaxableAmountSnapshot ?? (i.OriginalSaleItem.Quantity == 0m ? 0m
                        : i.OriginalSaleItem.TaxableAmount * i.ReturnQuantity / i.OriginalSaleItem.Quantity)),
                    r.TotalRefundableAmount,
                }).ToListAsync(ct);
            rows = page.Select(r => new ReportDocumentRow
            {
                Kind = "return", Id = r.Id, Number = r.Number.Length > 0 ? $"Return of {r.Number}" : "Return",
                Date = ReportScopes.IndiaDate(r.ReturnDate), ShopId = r.ShopId, Party = r.Party,
                Taxable = r.Taxable, Tax = r.TotalRefundableAmount - r.Taxable, Total = r.TotalRefundableAmount,
            }).ToList();
        }
        else
        {
            var bills = ReportScopes.Bills(_db, tenantId, sc, q.From, q.To);
            if (q.SupplierId is Guid sid) bills = bills.Where(b => b.SupplierId == sid);
            total = await bills.CountAsync(ct);
            var page = await bills.OrderByDescending(b => b.BillDate).ThenByDescending(b => b.BillNumber)
                .Skip(skip).Take(take)
                .Select(b => new { b.Id, b.BillNumber, b.BillDate, Supplier = b.Supplier.Name, b.SubTotal, b.TaxTotal, b.GrandTotal })
                .ToListAsync(ct);
            var billIds = page.Select(b => b.Id).ToList();
            var shopOf = await _db.SupplierLedgers.AsNoTracking()
                .Where(l => l.TenantId == tenantId && l.MovementType == SupplierLedgerMovementType.BillPosted && billIds.Contains(l.ReferenceId))
                .Select(l => new { l.ReferenceId, l.ShopId }).ToListAsync(ct);
            rows = page.Select(b => new ReportDocumentRow
            {
                Kind = "purchase", Id = b.Id, Number = b.BillNumber, Date = b.BillDate,
                ShopId = shopOf.FirstOrDefault(x => x.ReferenceId == b.Id)?.ShopId, Party = b.Supplier,
                Taxable = b.SubTotal, Tax = b.TaxTotal, Total = b.GrandTotal,
            }).ToList();
        }

        return Result<ReportDocuments>.Success(new ReportDocuments
        {
            ScopeInfo = sc.Info, Kind = kind, Page = q.Page, PageSize = take, TotalCount = total, Rows = rows,
        });
    }
}
