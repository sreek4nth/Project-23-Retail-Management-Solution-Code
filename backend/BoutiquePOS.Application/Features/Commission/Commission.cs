using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Commission;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Commission;

// ---------------------------------------------------------------------------------------------------------------
// W5 slice 1 (NR-19, ADM-13; check W5-01): painters, bill links, commission rule versions, the commission ledger,
// manual payouts and the painter statement. A mechanism only: DEC-08 is not approved (see the domain file).
//   - Painters: owner or manager adds and changes them; the counter sees only active names.
//   - Link: the cashier who made the bill (same business day) or an owner/manager of the bill's shop; once only.
//   - Rule: owner only; a new version starts when saved (never back-dated); "Stopped" ends commission.
//   - Ledger: CommissionPosting.SyncAsync writes Earned / ReturnAdjustment / VoidAdjustment rows from the posted
//     bills, returns and voids, each once (unique indexes back it), in bounded batches.
//   - Payout: owner or manager; never more than the balance; cash from the payer's open shift, UPI/bank with a
//     reference; once per operation ID.
// ---------------------------------------------------------------------------------------------------------------

public static class CommissionErrors
{
    public const string Invalid = "commission_invalid";
    public const string Forbidden = "commission_forbidden";
    public const string NotFound = "commission_not_found";
    public const string AlreadyLinked = "painter_already_linked";
    public const string MoreThanBalance = "payout_more_than_balance";
}

public class PainterItem
{
    public Guid PainterId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Mobile { get; set; }
    public string? Note { get; set; }
    public bool IsActive { get; set; }
    /// <summary>Only for an owner or manager: the sum of the painter's ledger rows.</summary>
    public decimal? Balance { get; set; }
    public decimal? Earned { get; set; }
    public decimal? Adjusted { get; set; }
    public decimal? Paid { get; set; }
    public int? LinkedBills { get; set; }
}

public class CommissionRuleItem
{
    public Guid RuleId { get; set; }
    public int Version { get; set; }
    public string Basis { get; set; } = string.Empty;
    public decimal RatePercent { get; set; }
    public DateTime EffectiveFrom { get; set; }
    public string? Note { get; set; }
    public string SetBy { get; set; } = string.Empty;
}

public class CommissionEntryItem
{
    public Guid EntryId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
    public string? Document { get; set; }        // bill number, return or payout mode/reference
    public int? RuleVersion { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal Amount { get; set; }
    public Guid? ShopId { get; set; }
}

public class PainterStatement
{
    public PainterItem Painter { get; set; } = new();
    public List<CommissionEntryItem> Entries { get; set; } = new();
    public bool MoreEntries { get; set; }
    public CommissionRuleItem? CurrentRule { get; set; }
    public int UnearnedBills { get; set; }        // linked bills with no rule in force at their time
}

internal static class CommissionAccess
{
    public static bool IsOwner(ICurrentUserContext u) => u.Role is nameof(UserRole.BoutiqueOwner) or nameof(UserRole.SuperAdmin);
}

internal static class CommissionRead
{
    public static async Task<Dictionary<Guid, (decimal Earned, decimal Adjusted, decimal Paid, decimal Balance)>> TotalsAsync(
        IAppDbContext db, Guid tenantId, IReadOnlyCollection<Guid> painterIds, CancellationToken ct)
    {
        var rows = await db.CommissionEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantId && painterIds.Contains(e.PainterId))
            .GroupBy(e => new { e.PainterId, e.Kind })
            .Select(g => new { g.Key.PainterId, g.Key.Kind, Sum = g.Sum(e => e.Amount) })
            .ToListAsync(ct);
        return painterIds.ToDictionary(id => id, id =>
        {
            var mine = rows.Where(r => r.PainterId == id).ToList();
            var earned = mine.Where(r => r.Kind == CommissionEntryKind.Earned).Sum(r => r.Sum);
            var adjusted = mine.Where(r => r.Kind is CommissionEntryKind.ReturnAdjustment or CommissionEntryKind.VoidAdjustment).Sum(r => r.Sum);
            var paid = mine.Where(r => r.Kind == CommissionEntryKind.Payout).Sum(r => r.Sum);
            return (earned, adjusted, paid, earned + adjusted + paid);
        });
    }

    public static async Task<CommissionRuleItem?> CurrentRuleAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var r = await db.CommissionRules.AsNoTracking().Where(x => x.TenantId == tenantId)
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        return r is null ? null : await ToItemAsync(db, r, ct);
    }

    public static async Task<CommissionRuleItem> ToItemAsync(IAppDbContext db, CommissionRule r, CancellationToken ct) => new()
    {
        RuleId = r.Id, Version = r.Version, Basis = r.Basis.ToString(), RatePercent = r.RatePercent, EffectiveFrom = r.EffectiveFrom,
        Note = r.Note, SetBy = await db.Users.AsNoTracking().Where(u => u.Id == r.SetByUserId).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? string.Empty,
    };
}

/// <summary>Writes the ledger rows that follow from posted bills, returns and voids. Idempotent and bounded.</summary>
public static class CommissionPosting
{
    public const int Batch = 500;

    public static decimal CalcCommission(decimal baseAmount, decimal ratePercent) =>
        Math.Round(baseAmount * ratePercent / 100m, 2, MidpointRounding.AwayFromZero);

    public static async Task SyncAsync(IAppDbContext db, Guid tenantId, Guid? painterId, CancellationToken ct)
    {
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var lockKey = $"commission:{tenantId}";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var rules = await db.CommissionRules.AsNoTracking().Where(r => r.TenantId == tenantId).OrderBy(r => r.Version).ToListAsync(ct);
        var now = DateTime.UtcNow;

        // 1. Earned: linked, posted, not voided bills with no Earned row, at the rule in force at the bill's time.
        if (rules.Count > 0)
        {
            var firstStart = rules.Min(r => r.EffectiveFrom);
            var toEarn = await (
                from l in db.PainterSaleLinks.AsNoTracking()
                join s in db.Sales.AsNoTracking() on l.SaleId equals s.Id
                where l.TenantId == tenantId && (painterId == null || l.PainterId == painterId)
                      && s.VoidedAt == null && s.CreatedAt >= firstStart
                      && !db.CommissionEntries.Any(e => e.TenantId == tenantId && e.SaleId == l.SaleId && e.Kind == CommissionEntryKind.Earned)
                orderby s.CreatedAt
                select new { l.PainterId, l.SaleId, s.CreatedAt, s.TaxableTotal, s.GrandTotal, l.ShopId, l.LegalEntityId }
            ).Take(Batch).ToListAsync(ct);
            foreach (var b in toEarn)
            {
                var rule = rules.Where(r => r.EffectiveFrom <= b.CreatedAt).OrderByDescending(r => r.Version).FirstOrDefault();
                if (rule is null || rule.Basis == CommissionBasis.Stopped || rule.RatePercent <= 0m) continue;
                var baseAmount = rule.Basis == CommissionBasis.TaxableValue ? b.TaxableTotal : b.GrandTotal;
                db.CommissionEntries.Add(new CommissionEntry
                {
                    TenantId = tenantId, PainterId = b.PainterId, Kind = CommissionEntryKind.Earned, SaleId = b.SaleId,
                    RuleId = rule.Id, RuleVersion = rule.Version, BaseAmount = baseAmount, Amount = CalcCommission(baseAmount, rule.RatePercent),
                    ShopId = b.ShopId, LegalEntityId = b.LegalEntityId, OccurredAt = b.CreatedAt, CreatedAt = now,
                });
            }
            await db.SaveChangesAsync(ct);
        }

        // 2. Posted returns of earned bills, at the same rule; never more than what is still earned on the bill.
        var toReturn = await (
            from e in db.CommissionEntries.AsNoTracking()
            join r in db.SaleReturns.AsNoTracking() on e.SaleId equals (Guid?)r.OriginalSaleId
            where e.TenantId == tenantId && e.Kind == CommissionEntryKind.Earned && (painterId == null || e.PainterId == painterId)
                  && r.TenantId == tenantId && r.Status != ReturnStatus.Pending
                  && !db.CommissionEntries.Any(x => x.TenantId == tenantId && x.SaleReturnId == r.Id && x.Kind == CommissionEntryKind.ReturnAdjustment)
            orderby r.ReturnDate
            select new { Earned = e, ReturnId = r.Id, r.ReturnDate, r.TotalRefundableAmount }
        ).Take(Batch).ToListAsync(ct);
        var takenNow = new Dictionary<Guid, decimal>();   // return adjustments added in this run, per bill
        foreach (var x in toReturn)
        {
            var rule = rules.FirstOrDefault(r => r.Id == x.Earned.RuleId);
            if (rule is null) continue;
            var returnedBase = rule.Basis == CommissionBasis.TaxableValue
                ? await db.SaleReturnItems.AsNoTracking().Where(i => i.SaleReturnId == x.ReturnId)
                    .SumAsync(i => i.TaxableAmountSnapshot ?? i.LineTotal, ct)
                : x.TotalRefundableAmount;
            var saleId = x.Earned.SaleId!.Value;
            var stillEarned = x.Earned.Amount + await db.CommissionEntries.AsNoTracking()
                .Where(e => e.TenantId == tenantId && e.SaleId == saleId && e.Kind != CommissionEntryKind.Earned && e.Kind != CommissionEntryKind.Payout)
                .SumAsync(e => e.Amount, ct)
                - takenNow.GetValueOrDefault(saleId);
            var take = Math.Min(CalcCommission(returnedBase, rule.RatePercent), Math.Max(stillEarned, 0m));
            takenNow[saleId] = takenNow.GetValueOrDefault(saleId) + take;
            db.CommissionEntries.Add(new CommissionEntry
            {
                TenantId = tenantId, PainterId = x.Earned.PainterId, Kind = CommissionEntryKind.ReturnAdjustment,
                SaleId = x.Earned.SaleId, SaleReturnId = x.ReturnId, RuleId = rule.Id, RuleVersion = rule.Version,
                BaseAmount = returnedBase, Amount = -take, ShopId = x.Earned.ShopId, LegalEntityId = x.Earned.LegalEntityId,
                OccurredAt = x.ReturnDate, CreatedAt = now,
            });
        }
        if (toReturn.Count > 0) await db.SaveChangesAsync(ct);

        // 3. Voided bills: take back whatever is still earned on the bill.
        var toVoid = await (
            from e in db.CommissionEntries.AsNoTracking()
            join s in db.Sales.AsNoTracking() on e.SaleId equals (Guid?)s.Id
            where e.TenantId == tenantId && e.Kind == CommissionEntryKind.Earned && s.VoidedAt != null
                  && (painterId == null || e.PainterId == painterId)
                  && !db.CommissionEntries.Any(x => x.TenantId == tenantId && x.SaleId == e.SaleId && x.Kind == CommissionEntryKind.VoidAdjustment)
            select new { Earned = e, VoidedAt = s.VoidedAt!.Value }
        ).Take(Batch).ToListAsync(ct);
        foreach (var x in toVoid)
        {
            var still = await db.CommissionEntries.AsNoTracking()
                .Where(e => e.TenantId == tenantId && e.SaleId == x.Earned.SaleId && e.Kind != CommissionEntryKind.Payout).SumAsync(e => e.Amount, ct);
            db.CommissionEntries.Add(new CommissionEntry
            {
                TenantId = tenantId, PainterId = x.Earned.PainterId, Kind = CommissionEntryKind.VoidAdjustment, SaleId = x.Earned.SaleId,
                RuleId = x.Earned.RuleId, RuleVersion = x.Earned.RuleVersion, BaseAmount = x.Earned.BaseAmount, Amount = -Math.Max(still, 0m),
                ShopId = x.Earned.ShopId, LegalEntityId = x.Earned.LegalEntityId, OccurredAt = x.VoidedAt, CreatedAt = now,
            });
        }
        if (toVoid.Count > 0) await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
    }
}

// ------------------------------------------------------------------ Painters

public class ListPainters_Query : IRequest<Result<List<PainterItem>>>
{
    public bool IncludeInactive { get; set; }
}

public class ListPainters_Handler : IRequestHandler<ListPainters_Query, Result<List<PainterItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public ListPainters_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<List<PainterItem>>> Handle(ListPainters_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var manager = RoleNames.IsManagerOrAbove(_user.Role);
        var painters = await _db.Painters.AsNoTracking()
            .Where(p => p.TenantId == tenantId && (p.IsActive || (manager && request.IncludeInactive)))
            .OrderBy(p => p.Name).Take(1000).ToListAsync(ct);
        var items = painters.Select(p => new PainterItem { PainterId = p.Id, Name = p.Name, IsActive = p.IsActive, Mobile = manager ? p.Mobile : null, Note = manager ? p.Note : null }).ToList();
        if (manager && items.Count > 0)
        {
            await CommissionPosting.SyncAsync(_db, tenantId, null, ct);
            var ids = items.Select(i => i.PainterId).ToList();
            var totals = await CommissionRead.TotalsAsync(_db, tenantId, ids, ct);
            var links = await _db.PainterSaleLinks.AsNoTracking().Where(l => l.TenantId == tenantId && ids.Contains(l.PainterId))
                .GroupBy(l => l.PainterId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
            foreach (var i in items)
            {
                var t = totals[i.PainterId];
                (i.Earned, i.Adjusted, i.Paid, i.Balance) = (t.Earned, t.Adjusted, t.Paid, t.Balance);
                i.LinkedBills = links.FirstOrDefault(l => l.Key == i.PainterId)?.Count ?? 0;
            }
        }
        return Result<List<PainterItem>>.Success(items);
    }
}

public class SavePainter_Command : IRequest<Result<PainterItem>>
{
    public Guid? PainterId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Mobile { get; set; }
    public string? Note { get; set; }
    public bool IsActive { get; set; } = true;
}

public class SavePainter_Handler : IRequestHandler<SavePainter_Command, Result<PainterItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public SavePainter_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<PainterItem>> Handle(SavePainter_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<PainterItem> Fail(string m, string c) => Result<PainterItem>.Failure(m, c);
        if (!RoleNames.IsManagerOrAbove(_user.Role)) return Fail("Only an owner or manager adds or changes painters.", CommissionErrors.Forbidden);
        var name = (request.Name ?? string.Empty).Trim();
        var mobile = string.IsNullOrWhiteSpace(request.Mobile) ? null : new string(request.Mobile.Where(char.IsDigit).ToArray());
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (name.Length < 2 || name.Length > 80) return Fail("Give the painter's name (2 to 80 letters).", CommissionErrors.Invalid);
        if (mobile is not null && mobile.Length != 10) return Fail("The mobile number has 10 digits.", CommissionErrors.Invalid);
        if (note is { Length: > 200 }) return Fail("The note can be at most 200 letters.", CommissionErrors.Invalid);
        if (mobile is not null && await _db.Painters.AnyAsync(p => p.TenantId == tenantId && p.Mobile == mobile && p.Id != request.PainterId, ct))
            return Fail("Another painter has this mobile number.", CommissionErrors.Invalid);

        Painter painter;
        if (request.PainterId is Guid id)
        {
            var found = await _db.Painters.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == id, ct);
            if (found is null) return Fail("Painter not found.", CommissionErrors.NotFound);
            painter = found;
            painter.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            painter = new Painter { TenantId = tenantId, CreatedByUserId = _user.UserId, CreatedAt = DateTime.UtcNow };
            _db.Painters.Add(painter);
        }
        painter.Name = name; painter.Mobile = mobile; painter.Note = note; painter.IsActive = request.IsActive;
        _audit.LogInTransaction(AuditAction.PainterChanged, "Painter",
            $"Painter {(request.PainterId is null ? "added" : "changed")}: {name}{(painter.IsActive ? "" : " (inactive)")}.", painter.Id);
        await _db.SaveChangesAsync(ct);
        return Result<PainterItem>.Success(new PainterItem { PainterId = painter.Id, Name = name, Mobile = mobile, Note = note, IsActive = painter.IsActive });
    }
}

// ------------------------------------------------------------------ Rule versions (owner)

public class GetCommissionRules_Query : IRequest<Result<List<CommissionRuleItem>>> { }

public class GetCommissionRules_Handler : IRequestHandler<GetCommissionRules_Query, Result<List<CommissionRuleItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetCommissionRules_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<List<CommissionRuleItem>>> Handle(GetCommissionRules_Query request, CancellationToken ct)
    {
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<List<CommissionRuleItem>>.Failure("Only an owner or manager sees the commission rule.", CommissionErrors.Forbidden);
        var rules = await _db.CommissionRules.AsNoTracking().Where(r => r.TenantId == _tenant.TenantId)
            .OrderByDescending(r => r.Version).Take(100).ToListAsync(ct);
        var items = new List<CommissionRuleItem>();
        foreach (var r in rules) items.Add(await CommissionRead.ToItemAsync(_db, r, ct));
        return Result<List<CommissionRuleItem>>.Success(items);
    }
}

public class SetCommissionRule_Command : IRequest<Result<CommissionRuleItem>>
{
    public CommissionBasis Basis { get; set; }
    public decimal RatePercent { get; set; }
    public string? Note { get; set; }
}

public class SetCommissionRule_Handler : IRequestHandler<SetCommissionRule_Command, Result<CommissionRuleItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public SetCommissionRule_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<CommissionRuleItem>> Handle(SetCommissionRule_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<CommissionRuleItem> Fail(string m, string c) => Result<CommissionRuleItem>.Failure(m, c);
        if (_user.Role != nameof(UserRole.BoutiqueOwner)) return Fail("Only the owner sets the commission rule.", CommissionErrors.Forbidden);
        if (!Enum.IsDefined(request.Basis)) return Fail("Choose how commission is worked out.", CommissionErrors.Invalid);
        var rate = request.Basis == CommissionBasis.Stopped ? 0m : request.RatePercent;
        if (request.Basis != CommissionBasis.Stopped && (rate <= 0m || rate > 50m || decimal.Round(rate, 2) != rate))
            return Fail("The rate is a percent above 0 and at most 50, with up to 2 decimals.", CommissionErrors.Invalid);
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > 200 }) return Fail("The note can be at most 200 letters.", CommissionErrors.Invalid);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var lockKey = $"commission:{tenantId}";
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var last = await _db.CommissionRules.Where(r => r.TenantId == tenantId).MaxAsync(r => (int?)r.Version, ct) ?? 0;
        var now = DateTime.UtcNow;
        var rule = new CommissionRule
        {
            TenantId = tenantId, Version = last + 1, Basis = request.Basis, RatePercent = rate,
            EffectiveFrom = now, Note = note, SetByUserId = _user.UserId, CreatedAt = now,
        };
        _db.CommissionRules.Add(rule);
        _audit.LogInTransaction(AuditAction.CommissionRuleSet, "CommissionRule",
            $"Commission rule version {rule.Version}: {rule.Basis}{(rule.Basis == CommissionBasis.Stopped ? "" : $" {rate:0.##}%")}, from {now:u}. Not an approved customer policy unless DEC-08 says so.", rule.Id);
        await _db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<CommissionRuleItem>.Success(await CommissionRead.ToItemAsync(_db, rule, ct));
    }
}

// ------------------------------------------------------------------ Link a bill to a painter

public class LinkPainter_Command : IRequest<Result<PainterItem>>
{
    public Guid SaleId { get; set; }
    public Guid PainterId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

public class LinkPainter_Handler : IRequestHandler<LinkPainter_Command, Result<PainterItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public LinkPainter_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<PainterItem>> Handle(LinkPainter_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<PainterItem> Fail(string m, string c) => Result<PainterItem>.Failure(m, c);
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<PainterItem>(
            _db, tenantId, request.OperationKey, OperationJournal.PainterLink, OperationClaim.Fingerprint(request), ct);
        if (claimError is not null) return Fail(claimError, OperationClaim.KeyConflict);
        if (replay) return Result<PainterItem>.Success(stored!);

        var sale = await _db.Sales.AsNoTracking().Where(s => s.TenantId == tenantId && s.Id == request.SaleId)
            .Select(s => new { s.Id, s.ShopId, s.CashierUserId, s.CreatedAt, s.VoidedAt }).FirstOrDefaultAsync(ct);
        if (sale is null) return Fail("Bill not found.", CommissionErrors.NotFound);
        if (sale.VoidedAt is not null) return Fail("This bill was voided.", CommissionErrors.Invalid);
        var painter = await _db.Painters.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == request.PainterId && p.IsActive, ct);
        if (painter is null) return Fail("Choose an active painter.", CommissionErrors.NotFound);

        var config = await _db.ShopConfigurations.AsNoTracking().FirstOrDefaultAsync(c => c.TenantId == tenantId, ct) ?? new ShopConfiguration();
        var now = DateTime.UtcNow;
        var allowed = RoleNames.IsManagerOrAbove(_user.Role)
            ? sale.ShopId is null || await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, sale.ShopId.Value, ShopCapability.View, ct)
            : sale.CashierUserId == _user.UserId
              && BusinessDayResolver.GetBusinessDate(sale.CreatedAt, config) == BusinessDayResolver.GetBusinessDate(now, config);
        if (!allowed)
            return Fail("Only the cashier of the bill (the same day) or an owner/manager of its shop can name the painter.", CommissionErrors.Forbidden);

        var lockKey = $"painterlink:{tenantId}:{sale.Id}";
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var existing = await _db.PainterSaleLinks.AsNoTracking().FirstOrDefaultAsync(l => l.TenantId == tenantId && l.SaleId == sale.Id, ct);
        if (existing is not null)
            return Fail("This bill already has a painter. It cannot be changed here.", CommissionErrors.AlreadyLinked);
        var book = await FinanceBooks.OfShopAsync(_db, tenantId, sale.ShopId, ct);
        _db.PainterSaleLinks.Add(new PainterSaleLink
        {
            TenantId = tenantId, SaleId = sale.Id, PainterId = painter.Id, ShopId = sale.ShopId ?? book.ShopId,
            LegalEntityId = book.LegalEntityId, LinkedByUserId = _user.UserId, LinkedAt = now, CreatedAt = now,
        });
        var invoice = await _db.Invoices.AsNoTracking().Where(i => i.SaleId == sale.Id).Select(i => i.InvoiceNumber).FirstOrDefaultAsync(ct);
        _audit.LogInTransaction(AuditAction.PainterLinked, "PainterSaleLink", $"Bill {invoice ?? sale.Id.ToString()} linked to painter {painter.Name}.", sale.Id);
        await _db.SaveChangesAsync(ct);
        var item = new PainterItem { PainterId = painter.Id, Name = painter.Name, IsActive = true };
        await OperationClaim.StoreAsync(_db, tenantId, request.OperationKey, item, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<PainterItem>.Success(item);
    }
}

// ------------------------------------------------------------------ Statement and payout (owner or manager)

public class GetPainterStatement_Query : IRequest<Result<PainterStatement>>
{
    public Guid PainterId { get; set; }
}

public class GetPainterStatement_Handler : IRequestHandler<GetPainterStatement_Query, Result<PainterStatement>>
{
    public const int MaxEntries = 300;
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetPainterStatement_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<PainterStatement>> Handle(GetPainterStatement_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<PainterStatement>.Failure("Only an owner or manager sees a painter's commission.", CommissionErrors.Forbidden);
        var painter = await _db.Painters.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == request.PainterId, ct);
        if (painter is null) return Result<PainterStatement>.Failure("Painter not found.", CommissionErrors.NotFound);
        await CommissionPosting.SyncAsync(_db, tenantId, painter.Id, ct);
        return Result<PainterStatement>.Success(await StatementAsync(_db, tenantId, painter, ct));
    }

    internal static async Task<PainterStatement> StatementAsync(IAppDbContext db, Guid tenantId, Painter painter, CancellationToken ct)
    {
        var t = (await CommissionRead.TotalsAsync(db, tenantId, new[] { painter.Id }, ct))[painter.Id];
        var rows = await db.CommissionEntries.AsNoTracking().Where(e => e.TenantId == tenantId && e.PainterId == painter.Id)
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.CreatedAt).Take(MaxEntries + 1).ToListAsync(ct);
        var saleIds = rows.Where(r => r.SaleId != null).Select(r => r.SaleId!.Value).Distinct().ToList();
        var bills = await db.Invoices.AsNoTracking().Where(i => saleIds.Contains(i.SaleId)).Select(i => new { i.SaleId, i.InvoiceNumber }).ToListAsync(ct);
        var payoutIds = rows.Where(r => r.PayoutId != null).Select(r => r.PayoutId!.Value).ToList();
        var payouts = await db.CommissionPayouts.AsNoTracking().Where(p => payoutIds.Contains(p.Id))
            .Select(p => new { p.Id, p.PaymentMode, p.Reference }).ToListAsync(ct);
        var linked = await db.PainterSaleLinks.AsNoTracking().Where(l => l.TenantId == tenantId && l.PainterId == painter.Id).Select(l => l.SaleId).ToListAsync(ct);
        var earnedSales = await db.CommissionEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.PainterId == painter.Id && e.Kind == CommissionEntryKind.Earned).Select(e => e.SaleId!.Value).ToListAsync(ct);
        var voided = await db.Sales.AsNoTracking().Where(s => linked.Contains(s.Id) && s.VoidedAt != null).Select(s => s.Id).ToListAsync(ct);
        return new PainterStatement
        {
            Painter = new PainterItem
            {
                PainterId = painter.Id, Name = painter.Name, Mobile = painter.Mobile, Note = painter.Note, IsActive = painter.IsActive,
                Earned = t.Earned, Adjusted = t.Adjusted, Paid = t.Paid, Balance = t.Balance, LinkedBills = linked.Count,
            },
            Entries = rows.Take(MaxEntries).Select(r => new CommissionEntryItem
            {
                EntryId = r.Id, Kind = r.Kind.ToString(), OccurredAt = r.OccurredAt, RuleVersion = r.RuleVersion, BaseAmount = r.BaseAmount,
                Amount = r.Amount, ShopId = r.ShopId,
                Document = r.Kind == CommissionEntryKind.Payout
                    ? payouts.Where(p => p.Id == r.PayoutId).Select(p => p.PaymentMode + (p.Reference is null ? "" : " " + p.Reference)).FirstOrDefault()
                    : bills.Where(b => b.SaleId == r.SaleId).Select(b => b.InvoiceNumber).FirstOrDefault(),
            }).ToList(),
            MoreEntries = rows.Count > MaxEntries,
            CurrentRule = await CommissionRead.CurrentRuleAsync(db, tenantId, ct),
            UnearnedBills = linked.Except(earnedSales).Except(voided).Count(),
        };
    }
}

public class PayCommission_Command : IRequest<Result<PainterStatement>>
{
    public Guid PainterId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; } = PaymentMode.Cash;
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public Guid? ShopId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

public class PayCommission_Handler : IRequestHandler<PayCommission_Command, Result<PainterStatement>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public PayCommission_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<PainterStatement>> Handle(PayCommission_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<PainterStatement> Fail(string m, string c) => Result<PainterStatement>.Failure(m, c);
        if (!RoleNames.IsManagerOrAbove(_user.Role)) return Fail("Only an owner or manager pays commission.", CommissionErrors.Forbidden);
        if (request.Amount <= 0m || decimal.Round(request.Amount, 2) != request.Amount) return Fail("Give an amount above zero (up to 2 decimals).", CommissionErrors.Invalid);
        if (request.PaymentMode is not (PaymentMode.Cash or PaymentMode.UPI))
            return Fail("Commission is paid in cash or by UPI / bank (with its reference).", CommissionErrors.Invalid);
        var reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim();
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var isCash = request.PaymentMode == PaymentMode.Cash;
        if (!isCash && (reference is null || reference.Length < 3 || reference.Length > 60))
            return Fail("Give the UPI or bank reference (3 to 60 letters).", CommissionErrors.Invalid);
        if (note is { Length: > 200 }) return Fail("The note can be at most 200 letters.", CommissionErrors.Invalid);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<PainterStatement>(
            _db, tenantId, request.OperationKey, OperationJournal.CommissionPayout, OperationClaim.Fingerprint(request), ct);
        if (claimError is not null) return Fail(claimError, OperationClaim.KeyConflict);
        if (replay) return Result<PainterStatement>.Success(stored!);

        var painter = await _db.Painters.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == request.PainterId, ct);
        if (painter is null) return Fail("Painter not found.", CommissionErrors.NotFound);
        // The ledger is brought up to date and locked (same advisory lock), then the balance is read.
        await CommissionPosting.SyncAsync(_db, tenantId, painter.Id, ct);
        var balance = await _db.CommissionEntries.Where(e => e.TenantId == tenantId && e.PainterId == painter.Id).SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        if (request.Amount > balance)
            return Fail($"The painter's balance is {balance:0.00}. A payout cannot be more than that (no advance).", CommissionErrors.MoreThanBalance);

        var (shiftId, shiftError) = await ShiftGuard.ResolveForPostingAsync(_db, tenantId, _user.UserId, isCash, ct);
        if (shiftError is not null) return Fail(shiftError, ShiftGuard.NoOpenShiftCode);
        var (book, bookError) = await FinanceBooks.ForPostingAsync(_db, tenantId, _user.UserId, _user.Role, shiftId, request.ShopId, ct);
        if (bookError is not null) return Fail(bookError, CommissionErrors.Forbidden);
        var config = await _db.ShopConfigurations.AsNoTracking().FirstOrDefaultAsync(c => c.TenantId == tenantId, ct) ?? new ShopConfiguration();
        var now = DateTime.UtcNow;
        var businessDate = BusinessDayResolver.GetBusinessDate(now, config);

        var payout = new CommissionPayout
        {
            TenantId = tenantId, PainterId = painter.Id, Amount = request.Amount, PaymentMode = request.PaymentMode, Reference = reference,
            Note = note, ShiftId = shiftId, ShopId = book.ShopId, LegalEntityId = book.LegalEntityId, BusinessDate = businessDate,
            PaidByUserId = _user.UserId, PaidAt = now, CreatedAt = now,
        };
        if (isCash)
        {
            var movement = new CashMovement
            {
                TenantId = tenantId, ShiftId = shiftId!.Value, Type = CashMovementType.PaidOut, Reason = CashMovementReason.CommissionPayout,
                Amount = request.Amount, ReasonDetail = $"Painter commission: {painter.Name}", BusinessDate = businessDate,
                OccurredAt = now, RecordedByUserId = _user.UserId, CreatedAt = now,
            };
            _db.CashMovements.Add(movement);
            payout.CashMovementId = movement.Id;
        }
        _db.CommissionPayouts.Add(payout);
        _db.CommissionEntries.Add(new CommissionEntry
        {
            TenantId = tenantId, PainterId = painter.Id, Kind = CommissionEntryKind.Payout, PayoutId = payout.Id, BaseAmount = request.Amount,
            Amount = -request.Amount, ShopId = book.ShopId, LegalEntityId = book.LegalEntityId, OccurredAt = now, CreatedAt = now,
        });
        _audit.LogInTransaction(AuditAction.CommissionPaid, "CommissionPayout",
            $"Commission paid to {painter.Name}: {request.Amount:0.00} by {request.PaymentMode}{(reference is null ? "" : $" ({reference})")}.", payout.Id);
        await _db.SaveChangesAsync(ct);
        var statement = await GetPainterStatement_Handler.StatementAsync(_db, tenantId, painter, ct);
        await OperationClaim.StoreAsync(_db, tenantId, request.OperationKey, statement, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<PainterStatement>.Success(statement);
    }
}
