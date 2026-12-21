using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Application.Features.Rates;
using BoutiquePOS.Application.Features.Units;
using BoutiquePOS.Domain.Entities.Estimates;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Estimates;

// W2 slice 6a (NR-08, NR-09): estimates.
// - Priced by the server with the billing rules: selling price or a chosen rate (rate choice only
//   for managers/owners unless allowed), item units converted exactly, tax by the item's GST rate
//   and tax-inclusive flag. The priced values are saved on the lines (snapshots).
// - No stock, tax or money effect. Stock is checked when lines are converted (W2-6b).
// - Copy (clone) makes a new Draft linked to its origin; the origin is never changed.
// - Only a Draft can be edited, and only from the version the screen loaded (expected version).
// - Once the group has shops, an estimate belongs to a shop: the user needs Sell there to make or
//   change it, and staff only see estimates of their shops.
// Customer rules are not final (DEC-02/03): development defaults, see the W2 entry record.

// ---- Shared shapes -------------------------------------------------------------------

public class EstimateLineInput
{
    public Guid ProductVariantId { get; set; }
    // Base-unit quantity. With UnitId, it must equal EnteredQuantity x the unit's factor.
    public decimal Quantity { get; set; }
    public Guid? UnitId { get; set; }
    public decimal? EnteredQuantity { get; set; }
    public int? RateSlot { get; set; }
}

public class EstimateLineResponse
{
    public Guid LineId { get; set; }
    public int LineNumber { get; set; }
    public Guid ProductVariantId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string? HsnCode { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public int? RateSlot { get; set; }
    public string? RateName { get; set; }
    public Guid? UnitId { get; set; }
    public string? EnteredUnitCode { get; set; }
    public decimal? EnteredUnitFactor { get; set; }
    public decimal? EnteredQuantity { get; set; }
    public decimal GstRate { get; set; }
    public bool TaxInclusive { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstAmount { get; set; }
    public decimal LineTotal { get; set; }
    public Guid? ConvertedSaleId { get; set; }
    // W2 slice 6b: invoice number of the bill this line went to (filled when viewing one estimate).
    public string? ConvertedInvoiceNumber { get; set; }
}

public class EstimateResponse
{
    public Guid EstimateId { get; set; }
    public string EstimateNumber { get; set; } = string.Empty;
    public EstimateStatus Status { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? OriginEstimateId { get; set; }
    public string? OriginEstimateNumber { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? Notes { get; set; }
    public decimal SubTotal { get; set; }
    public decimal TaxableTotal { get; set; }
    public decimal GstTotal { get; set; }
    public decimal GrandTotal { get; set; }
    public int Version { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public List<EstimateLineResponse> Lines { get; set; } = new();

    // W2 slice 9 (NR-21, check W2-04): who issues the estimate, for the printed / PDF document.
    // Filled when one estimate is read: the business name and GSTIN from the GST settings, and the shop.
    public string? SellerName { get; set; }
    public string? SellerGstin { get; set; }
    public string? ShopLabel { get; set; }

    public static EstimateResponse From(Estimate e) => new()
    {
        EstimateId = e.Id,
        EstimateNumber = e.EstimateNumber,
        Status = e.Status,
        ShopId = e.ShopId,
        OriginEstimateId = e.OriginEstimateId,
        OriginEstimateNumber = e.OriginEstimateNumber,
        CustomerName = e.CustomerName,
        CustomerPhone = e.CustomerPhone,
        Notes = e.Notes,
        SubTotal = e.SubTotal,
        TaxableTotal = e.TaxableTotal,
        GstTotal = e.GstTotal,
        GrandTotal = e.GrandTotal,
        Version = e.Version,
        CreatedAt = e.CreatedAt,
        UpdatedAt = e.UpdatedAt,
        Lines = e.Lines.OrderBy(l => l.LineNumber).Select(l => new EstimateLineResponse
        {
            LineId = l.Id,
            LineNumber = l.LineNumber,
            ProductVariantId = l.ProductVariantId,
            ProductId = l.ProductId,
            ProductName = l.ProductNameSnapshot,
            Sku = l.SkuSnapshot,
            HsnCode = l.HsnCodeSnapshot,
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice,
            RateSlot = l.RateSlot,
            RateName = l.RateName,
            UnitId = l.EnteredUnitId,
            EnteredUnitCode = l.EnteredUnitCode,
            EnteredUnitFactor = l.EnteredUnitFactor,
            EnteredQuantity = l.EnteredQuantity,
            GstRate = l.GstRate,
            TaxInclusive = l.TaxInclusive,
            TaxableAmount = l.TaxableAmount,
            GstAmount = l.GstAmount,
            LineTotal = l.LineTotal,
            ConvertedSaleId = l.ConvertedSaleId,
        }).ToList(),
    };
}

public static class EstimateErrors
{
    public const string NotFound = "estimate_not_found";
    public const string Changed = "estimate_changed";
    public const string NotEditable = "estimate_not_editable";
    public const string Invalid = "estimate_invalid";
}

// ---- Pricing (same rules as billing) -------------------------------------------------

public static class EstimatePricing
{
    public const int MaxLines = 200;

    public sealed record Priced(List<EstimateLine> Lines, decimal SubTotal, decimal TaxableTotal, decimal GstTotal, decimal GrandTotal);

    public static async Task<(Priced? Result, string? Error, string? Code)> PriceAsync(
        IAppDbContext db, Guid tenantId, string? role, IReadOnlyList<EstimateLineInput> input, CancellationToken ct)
    {
        if (input.Count == 0)
            return (null, "Add at least one item.", EstimateErrors.Invalid);
        if (input.Count > MaxLines)
            return (null, $"An estimate can have at most {MaxLines} lines.", EstimateErrors.Invalid);
        if (input.Select(i => i.ProductVariantId).Distinct().Count() != input.Count)
            return (null, "Each item can appear only once. Change the quantity instead.", EstimateErrors.Invalid);
        foreach (var i in input)
        {
            if (i.Quantity <= 0m || decimal.Round(i.Quantity, 3) != i.Quantity || i.Quantity > 100000m)
                return (null, "Quantity must be greater than zero with at most 3 decimal places.", "invalid_quantity");
            if (i.RateSlot is < 1 or > 5)
                return (null, "Rate must be 1 to 5.", EstimateErrors.Invalid);
        }

        var ids = input.Select(i => i.ProductVariantId).ToList();
        var variants = await db.ProductVariants.AsNoTracking()
            .Include(v => v.Product)
            .Where(v => v.TenantId == tenantId && ids.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, ct);
        foreach (var i in input)
        {
            if (!variants.TryGetValue(i.ProductVariantId, out var v) || !v.IsActive || !v.Product.IsActive)
                return (null, $"Item {i.ProductVariantId} not found or is inactive.", EstimateErrors.Invalid);
        }

        // Units: exact conversion, as in billing (W2-4a); base-unit decimals (W2-5).
        var units = new Dictionary<Guid, (LineUnitSnapshot Snapshot, Guid UnitId)>();
        foreach (var i in input.Where(i => i.UnitId.HasValue))
        {
            var (baseQuantity, snapshot, unitError) = await LineUnits.ResolveForSaleAsync(
                db, tenantId, i.ProductVariantId, i.UnitId!.Value, i.EnteredQuantity, ct);
            if (unitError is not null)
                return (null, unitError, "invalid_unit");
            if (baseQuantity != i.Quantity)
                return (null, $"{i.EnteredQuantity} {snapshot!.Code} is {baseQuantity} in the base unit, not {i.Quantity}.", "unit_quantity_mismatch");
            units[i.ProductVariantId] = (snapshot!, i.UnitId.Value);
        }
        var plain = input.Where(i => !i.UnitId.HasValue).Select(i => i.ProductVariantId).ToList();
        if (plain.Count > 0)
        {
            var baseUnits = await db.ProductVariantUnits.AsNoTracking()
                .Where(u => u.TenantId == tenantId && u.IsBase && plain.Contains(u.ProductVariantId))
                .Select(u => new { u.ProductVariantId, u.UnitOfMeasure.Code, u.UnitOfMeasure.DecimalPlaces })
                .ToListAsync(ct);
            foreach (var b in baseUnits)
            {
                var q = input.First(i => i.ProductVariantId == b.ProductVariantId).Quantity;
                if (decimal.Round(q, b.DecimalPlaces) != q)
                    return (null, $"{q} {b.Code} is not allowed: {b.Code} allows {b.DecimalPlaces} decimal places.", "invalid_quantity");
            }
        }

        // Rates: same permission and lookup as billing (W1 slice 7c).
        var prices = input.ToDictionary(i => i.ProductVariantId, i => variants[i.ProductVariantId].SellingPrice);
        var rateNames = new Dictionary<Guid, string>();
        var rateLines = input.Where(i => i.RateSlot.HasValue).ToList();
        if (rateLines.Count > 0)
        {
            if (!RoleNames.IsManagerOrAbove(role) && !await BillingRates.CashierMayChooseAsync(db, tenantId, ct))
                return (null, "Only an owner or manager can choose a selling rate.", "rate_choice_not_allowed");
            var rateIds = rateLines.Select(i => i.ProductVariantId).ToList();
            var rates = await db.VariantRates.AsNoTracking()
                .Where(r => r.TenantId == tenantId && rateIds.Contains(r.ProductVariantId))
                .ToListAsync(ct);
            foreach (var i in rateLines)
            {
                var slot = i.RateSlot!.Value;
                var v = variants[i.ProductVariantId];
                var name = await BillingRates.NameAsync(db, tenantId, slot, ct);
                var rate = rates.FirstOrDefault(r => r.ProductVariantId == i.ProductVariantId && r.Slot == slot);
                if (rate is null || rate.Price <= 0m)
                    return (null, $"{v.Product.Name} ({v.Sku}) has no {name}.", "rate_not_set");
                prices[i.ProductVariantId] = rate.Price;
                rateNames[i.ProductVariantId] = name;
            }
        }

        var calc = SaleCalculator.CalculateSale(input.Select(i =>
        {
            var v = variants[i.ProductVariantId];
            return new SaleCalculator.SaleLineCalcInput(v.Id, i.Quantity, prices[i.ProductVariantId], v.Product.GstRate, v.Product.IsTaxInclusive, null, null);
        }).ToList(), null, null);

        var lines = new List<EstimateLine>();
        var number = 0;
        foreach (var i in input)
        {
            var v = variants[i.ProductVariantId];
            var c = calc.Lines.First(l => l.ProductVariantId == i.ProductVariantId);
            var unit = units.TryGetValue(i.ProductVariantId, out var u) ? u : default;
            lines.Add(new EstimateLine
            {
                TenantId = tenantId,
                LineNumber = ++number,
                ProductVariantId = v.Id,
                ProductId = v.ProductId,
                ProductNameSnapshot = v.Product.Name,
                SkuSnapshot = v.Sku,
                HsnCodeSnapshot = v.Product.HsnCode,
                Quantity = i.Quantity,
                UnitPrice = prices[i.ProductVariantId],
                RateSlot = i.RateSlot,
                RateName = rateNames.GetValueOrDefault(i.ProductVariantId),
                EnteredUnitId = unit.Snapshot is null ? null : unit.UnitId,
                EnteredUnitCode = unit.Snapshot?.Code,
                EnteredUnitFactor = unit.Snapshot?.Factor,
                EnteredQuantity = unit.Snapshot?.EnteredQuantity,
                GstRate = c.GstRate,
                TaxInclusive = c.TaxInclusive,
                LineSubtotal = c.LineSubtotal,
                TaxableAmount = c.TaxableAmount,
                GstAmount = c.GstAmount,
                LineTotal = c.LineTotal,
            });
        }
        return (new Priced(lines, calc.SubTotal, calc.TaxableTotal, calc.GstTotal, calc.GrandTotal), null, null);
    }

    // Next number in the estimate series (same atomic series table as invoices, series EST).
    public static async Task<string> NextNumberAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var ist = TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"));
        var fyStart = ist.Month >= 4 ? ist.Year : ist.Year - 1;
        var fy = $"{fyStart.ToString()[2..]}-{(fyStart + 1).ToString()[2..]}";
        var storeId = Guid.Empty;
        const string series = "EST";
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO invoice_series (""Id"", ""Prefix"", ""CurrentNumber"", ""CreatedAt"", ""TenantId"", ""StoreId"", ""FinancialYear"", ""SeriesCode"")
            VALUES ({Guid.NewGuid()}, {series}, 1, {now}, {tenantId}, {storeId}, {fy}, {series})
            ON CONFLICT (""TenantId"", ""StoreId"", ""FinancialYear"", ""SeriesCode"") DO UPDATE
            SET ""CurrentNumber"" = invoice_series.""CurrentNumber"" + 1,
                ""UpdatedAt"" = {now}", ct);
        var current = await db.InvoiceSeries.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.StoreId == storeId && s.FinancialYear == fy && s.SeriesCode == series)
            .Select(s => s.CurrentNumber)
            .FirstAsync(ct);
        return $"EST/{fy}/{current:D4}";
    }

    public static void ApplyTotals(Estimate e, Priced p)
    {
        e.SubTotal = p.SubTotal;
        e.TaxableTotal = p.TaxableTotal;
        e.GstTotal = p.GstTotal;
        e.GrandTotal = p.GrandTotal;
    }

    // Shop rule for making or changing an estimate.
    public static async Task<(Guid? ShopId, string? Error)> ResolveShopAsync(
        IAppDbContext db, Guid tenantId, ICurrentUserContext user, Guid? requestedShopId, CancellationToken ct)
    {
        if (!await ShopScopeService.ShopsInUseAsync(db, tenantId, ct))
            return (null, null);
        if (requestedShopId is null)
            return (null, "Choose the shop for this estimate.");
        if (!await ShopScopeService.UserHasAsync(db, tenantId, user.UserId, user.Role, requestedShopId.Value, ShopCapability.Sell, ct))
            return (null, "You do not have Sell access in this shop.");
        return (requestedShopId, null);
    }

    public static string? Clean(string? s, int max) =>
        string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length > max ? s.Trim()[..max] : s.Trim());
}

// ---- Save (create or edit a draft) ----------------------------------------------------

public class SaveEstimate_Command : IRequest<Result<EstimateResponse>>
{
    public Guid? EstimateId { get; set; }          // null = new estimate
    public int? ExpectedVersion { get; set; }      // required when editing
    public Guid? ShopId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? Notes { get; set; }
    public List<EstimateLineInput> Lines { get; set; } = new();
}

public class SaveEstimate_Handler : IRequestHandler<SaveEstimate_Command, Result<EstimateResponse>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public SaveEstimate_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<EstimateResponse>> Handle(SaveEstimate_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var priced = await EstimatePricing.PriceAsync(_db, tenantId, _user.Role, request.Lines, ct);
        if (priced.Error is not null)
            return Result<EstimateResponse>.Failure(priced.Error, priced.Code!);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;

        Estimate estimate;
        if (request.EstimateId is null)
        {
            var (shopId, shopError) = await EstimatePricing.ResolveShopAsync(_db, tenantId, _user, request.ShopId, ct);
            if (shopError is not null)
                return Result<EstimateResponse>.Failure(shopError, "shop_access_denied");
            estimate = new Estimate
            {
                TenantId = tenantId,
                EstimateNumber = await EstimatePricing.NextNumberAsync(_db, tenantId, ct),
                ShopId = shopId,
                CreatedByUserId = _user.UserId,
            };
            _db.Estimates.Add(estimate);
        }
        else
        {
            var found = await _db.Estimates.Include(e => e.Lines)
                .FirstOrDefaultAsync(e => e.Id == request.EstimateId && e.TenantId == tenantId, ct);
            if (found is null || !await ShopScopeService.CanViewRecordAsync(_db, tenantId, _user.UserId, _user.Role, found.ShopId, ct))
                return Result<EstimateResponse>.Failure("Estimate not found.", EstimateErrors.NotFound);
            if (found.Status != EstimateStatus.Draft || found.Lines.Any(l => l.ConvertedSaleId != null))
                return Result<EstimateResponse>.Failure("Only a draft estimate can be changed. Make a copy instead.", EstimateErrors.NotEditable);
            if (request.ExpectedVersion != found.Version)
                return Result<EstimateResponse>.Failure("This estimate was changed by someone else. Reload it and try again.", EstimateErrors.Changed);
            if (found.ShopId.HasValue)
            {
                var (_, shopError) = await EstimatePricing.ResolveShopAsync(_db, tenantId, _user, found.ShopId, ct);
                if (shopError is not null)
                    return Result<EstimateResponse>.Failure(shopError, "shop_access_denied");
            }
            estimate = found;
            _db.EstimateLines.RemoveRange(estimate.Lines);
            estimate.Lines.Clear();
            estimate.Version += 1;
            estimate.UpdatedAt = DateTime.UtcNow;
        }

        estimate.CustomerName = EstimatePricing.Clean(request.CustomerName, 200);
        estimate.CustomerPhone = EstimatePricing.Clean(request.CustomerPhone, 20);
        estimate.Notes = EstimatePricing.Clean(request.Notes, 1000);
        foreach (var line in priced.Result!.Lines)
        {
            line.EstimateId = estimate.Id;
            // The new lines already have an Id. Added to a tracked estimate only through the
            // collection, EF would treat them as existing rows and try to UPDATE them (0 rows ->
            // concurrency error). Add them explicitly so they are INSERTed.
            if (request.EstimateId is not null)
                _db.EstimateLines.Add(line);
            // EF fix-up already puts an added line into estimate.Lines (EstimateId is set); adding it
            // again listed it twice in the response after an edit (the database had it once).
            if (!estimate.Lines.Contains(line))
                estimate.Lines.Add(line);
        }
        EstimatePricing.ApplyTotals(estimate, priced.Result);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<EstimateResponse>.Failure("This estimate was changed by someone else. Reload it and try again.", EstimateErrors.Changed);
        }
        if (tx is not null)
            await tx.CommitAsync(ct);
        return Result<EstimateResponse>.Success(EstimateResponse.From(estimate));
    }
}

// ---- Get one -------------------------------------------------------------------------

public class GetEstimate_Query : IRequest<Result<EstimateResponse>>
{
    public Guid EstimateId { get; set; }
}

public class GetEstimate_Handler : IRequestHandler<GetEstimate_Query, Result<EstimateResponse>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetEstimate_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<EstimateResponse>> Handle(GetEstimate_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var e = await _db.Estimates.AsNoTracking().Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == request.EstimateId && x.TenantId == tenantId, ct);
        if (e is null || !await ShopScopeService.CanViewRecordAsync(_db, tenantId, _user.UserId, _user.Role, e.ShopId, ct))
            return Result<EstimateResponse>.Failure("Estimate not found.", EstimateErrors.NotFound);
        var response = EstimateResponse.From(e);

        // W2 slice 6b: which invoice each converted line went to.
        var saleIds = e.Lines.Where(l => l.ConvertedSaleId != null).Select(l => l.ConvertedSaleId!.Value).Distinct().ToList();
        if (saleIds.Count > 0)
        {
            var numbers = await _db.Invoices.AsNoTracking()
                .Where(i => i.TenantId == tenantId && saleIds.Contains(i.SaleId))
                .ToDictionaryAsync(i => i.SaleId, i => i.InvoiceNumber, ct);
            foreach (var l in response.Lines.Where(l => l.ConvertedSaleId != null))
                l.ConvertedInvoiceNumber = numbers.GetValueOrDefault(l.ConvertedSaleId!.Value);
        }
        // W2 slice 9: issuer details for the estimate document (read only).
        var gst = await _db.GstConfigurations.AsNoTracking()
            .Where(g => g.TenantId == tenantId && g.IsActive)
            .Select(g => new { g.LegalBusinessName, g.GstRegistrationNumber })
            .FirstOrDefaultAsync(ct);
        response.SellerName = gst?.LegalBusinessName;
        response.SellerGstin = gst?.GstRegistrationNumber;
        if (e.ShopId is Guid shopId)
            response.ShopLabel = await _db.Shops.AsNoTracking().Where(s => s.Id == shopId)
                .Select(s => s.Code + " – " + s.Name).FirstOrDefaultAsync(ct);
        return Result<EstimateResponse>.Success(response);
    }
}

// ---- List ----------------------------------------------------------------------------

public class EstimateListItem
{
    public Guid EstimateId { get; set; }
    public string EstimateNumber { get; set; } = string.Empty;
    public EstimateStatus Status { get; set; }
    public string? CustomerName { get; set; }
    public string? OriginEstimateNumber { get; set; }
    public int LineCount { get; set; }
    public decimal GrandTotal { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ListEstimates_Query : IRequest<Result<PagedEstimates>>
{
    public string? Search { get; set; }
    public EstimateStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public class PagedEstimates
{
    public List<EstimateListItem> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class ListEstimates_Handler : IRequestHandler<ListEstimates_Query, Result<PagedEstimates>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public ListEstimates_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<PagedEstimates>> Handle(ListEstimates_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 100);
        var query = _db.Estimates.AsNoTracking().Where(e => e.TenantId == tenantId);

        var visible = await ShopScopeService.VisibleShopIdsAsync(_db, tenantId, _user.UserId, _user.Role, ct);
        if (visible is not null)
        {
            var ids = visible.ToList();
            query = query.Where(e => e.ShopId == null || ids.Contains(e.ShopId.Value));
        }
        if (request.Status.HasValue)
            query = query.Where(e => e.Status == request.Status.Value);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(e => e.EstimateNumber.ToLower().Contains(s)
                                     || (e.CustomerName != null && e.CustomerName.ToLower().Contains(s))
                                     || (e.CustomerPhone != null && e.CustomerPhone.Contains(s)));
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(e => e.CreatedAt)
            .Skip((page - 1) * size).Take(size)
            .Select(e => new EstimateListItem
            {
                EstimateId = e.Id,
                EstimateNumber = e.EstimateNumber,
                Status = e.Status,
                CustomerName = e.CustomerName,
                OriginEstimateNumber = e.OriginEstimateNumber,
                LineCount = e.Lines.Count,
                GrandTotal = e.GrandTotal,
                CreatedAt = e.CreatedAt,
            })
            .ToListAsync(ct);
        return Result<PagedEstimates>.Success(new PagedEstimates { Items = items, TotalCount = total, Page = page, PageSize = size });
    }
}

// ---- Copy (clone) --------------------------------------------------------------------

public class CloneEstimate_Command : IRequest<Result<EstimateResponse>>
{
    public Guid EstimateId { get; set; }
}

public class CloneEstimate_Handler : IRequestHandler<CloneEstimate_Command, Result<EstimateResponse>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public CloneEstimate_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<EstimateResponse>> Handle(CloneEstimate_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var origin = await _db.Estimates.AsNoTracking().Include(e => e.Lines)
            .FirstOrDefaultAsync(e => e.Id == request.EstimateId && e.TenantId == tenantId, ct);
        if (origin is null || !await ShopScopeService.CanViewRecordAsync(_db, tenantId, _user.UserId, _user.Role, origin.ShopId, ct))
            return Result<EstimateResponse>.Failure("Estimate not found.", EstimateErrors.NotFound);
        if (origin.ShopId.HasValue)
        {
            var (_, shopError) = await EstimatePricing.ResolveShopAsync(_db, tenantId, _user, origin.ShopId, ct);
            if (shopError is not null)
                return Result<EstimateResponse>.Failure(shopError, "shop_access_denied");
        }

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;

        // The copy keeps the origin's priced lines exactly (values, rates, units); it is repriced
        // only when it is edited. Conversion marks are not copied.
        var copy = new Estimate
        {
            TenantId = tenantId,
            EstimateNumber = await EstimatePricing.NextNumberAsync(_db, tenantId, ct),
            ShopId = origin.ShopId,
            OriginEstimateId = origin.Id,
            OriginEstimateNumber = origin.EstimateNumber,
            CustomerName = origin.CustomerName,
            CustomerPhone = origin.CustomerPhone,
            Notes = origin.Notes,
            CreatedByUserId = _user.UserId,
            SubTotal = origin.SubTotal,
            TaxableTotal = origin.TaxableTotal,
            GstTotal = origin.GstTotal,
            GrandTotal = origin.GrandTotal,
        };
        foreach (var l in origin.Lines.OrderBy(l => l.LineNumber))
        {
            copy.Lines.Add(new EstimateLine
            {
                TenantId = tenantId,
                EstimateId = copy.Id,
                LineNumber = l.LineNumber,
                ProductVariantId = l.ProductVariantId,
                ProductId = l.ProductId,
                ProductNameSnapshot = l.ProductNameSnapshot,
                SkuSnapshot = l.SkuSnapshot,
                HsnCodeSnapshot = l.HsnCodeSnapshot,
                Quantity = l.Quantity,
                UnitPrice = l.UnitPrice,
                RateSlot = l.RateSlot,
                RateName = l.RateName,
                EnteredUnitId = l.EnteredUnitId,
                EnteredUnitCode = l.EnteredUnitCode,
                EnteredUnitFactor = l.EnteredUnitFactor,
                EnteredQuantity = l.EnteredQuantity,
                GstRate = l.GstRate,
                TaxInclusive = l.TaxInclusive,
                LineSubtotal = l.LineSubtotal,
                TaxableAmount = l.TaxableAmount,
                GstAmount = l.GstAmount,
                LineTotal = l.LineTotal,
            });
        }
        _db.Estimates.Add(copy);
        await _db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return Result<EstimateResponse>.Success(EstimateResponse.From(copy));
    }
}

// ---- Cancel --------------------------------------------------------------------------

public class CancelEstimate_Command : IRequest<Result<EstimateResponse>>
{
    public Guid EstimateId { get; set; }
    public int ExpectedVersion { get; set; }
}

public class CancelEstimate_Handler : IRequestHandler<CancelEstimate_Command, Result<EstimateResponse>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public CancelEstimate_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<EstimateResponse>> Handle(CancelEstimate_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var e = await _db.Estimates.Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == request.EstimateId && x.TenantId == tenantId, ct);
        if (e is null || !await ShopScopeService.CanViewRecordAsync(_db, tenantId, _user.UserId, _user.Role, e.ShopId, ct))
            return Result<EstimateResponse>.Failure("Estimate not found.", EstimateErrors.NotFound);
        if (e.ShopId.HasValue)
        {
            var (_, shopError) = await EstimatePricing.ResolveShopAsync(_db, tenantId, _user, e.ShopId, ct);
            if (shopError is not null)
                return Result<EstimateResponse>.Failure(shopError, "shop_access_denied");
        }
        if (e.Status is EstimateStatus.Converted or EstimateStatus.Cancelled)
            return Result<EstimateResponse>.Failure("This estimate is already closed.", EstimateErrors.NotEditable);
        if (request.ExpectedVersion != e.Version)
            return Result<EstimateResponse>.Failure("This estimate was changed by someone else. Reload it and try again.", EstimateErrors.Changed);

        e.Status = EstimateStatus.Cancelled;   // converted lines (W2-6b) stay converted
        e.Version += 1;
        e.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result<EstimateResponse>.Success(EstimateResponse.From(e));
    }
}
