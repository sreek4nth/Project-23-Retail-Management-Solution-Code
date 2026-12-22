using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Finance;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.DayBook;

// W4 slice 5 (CTL-06, ENG-15, OPS-07; check W4-05): UPI and card payments of a shop's business day and their
// check against the bank / provider statement.
//   - Recorded: the cashier recorded it on a bill or collection. This is NOT a provider verification.
//   - Matched: an owner or manager found it on the statement (settlement reference required; one reference
//     cannot match two payments).
//   - Exception: not found, wrong amount, ... (note required). It stays on the exception list until matched.
// Every check is kept: a new check supersedes the previous one. Nothing here contacts a bank or provider, and
// no check changes a sale, a collection, a ledger or the drawer.

public static class TenderErrors
{
    public const string Invalid = "tender_check_invalid";
    public const string NotFound = "tender_not_found";
    public const string ReferenceUsed = "tender_reference_used";
    public const string Unchanged = "tender_unchanged";
}

public static class TenderSources
{
    public const string SaleTender = "SaleTender";
    public const string Collection = "Collection";
}

public class TenderItem
{
    public string SourceType { get; set; } = string.Empty;
    public Guid SourceId { get; set; }
    public DateTime At { get; set; }
    public string PaymentMode { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public string Document { get; set; } = string.Empty;
    public bool Cancelled { get; set; }   // sale voided or collection reversed
    public string State { get; set; } = "Recorded";
    public string? SettlementReference { get; set; }
    public string? Note { get; set; }
    public string? CheckedBy { get; set; }
    public DateTime? CheckedAt { get; set; }
}

public class TenderStateTotal
{
    public string State { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal Amount { get; set; }
}

public class TenderList
{
    public Guid ShopId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public List<TenderItem> Items { get; set; } = new();
    public List<TenderStateTotal> Totals { get; set; } = new();
}

public static class TenderBook
{
    private static readonly PaymentMode[] Checked = { PaymentMode.UPI, PaymentMode.Card };

    public static async Task<List<TenderItem>> ListAsync(IAppDbContext db, Guid tenantId, Guid shopId, DateOnly date, CancellationToken ct)
    {
        var config = await db.ShopConfigurations.AsNoTracking().FirstOrDefaultAsync(c => c.TenantId == tenantId, ct) ?? new ShopConfiguration();
        bool OnDay(DateTime at) => BusinessDayResolver.GetBusinessDate(at, config) == date;
        var winFrom = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue).AddDays(-2), DateTimeKind.Utc);
        var winTo = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MaxValue).AddDays(2), DateTimeKind.Utc);
        var shopShiftIds = await db.Shifts.AsNoTracking().Where(s => s.TenantId == tenantId && s.ShopId == shopId).Select(s => s.Id).ToListAsync(ct);

        var splits = await (
            from ps in db.PaymentSplits
            join p in db.Payments on ps.PaymentId equals p.Id
            join s in db.Sales on p.SaleId equals s.Id
            where s.TenantId == tenantId && s.CreatedAt >= winFrom && s.CreatedAt <= winTo
               && (ps.PaymentMode == PaymentMode.UPI || ps.PaymentMode == PaymentMode.Card)
               && (s.ShopId == shopId || (s.ShiftId != null && shopShiftIds.Contains(s.ShiftId.Value)))
            select new { ps.Id, s.CreatedAt, s.VoidedAt, SaleId = s.Id, ps.PaymentMode, ps.Amount, ps.ReferenceNumber }
        ).ToListAsync(ct);
        splits = splits.Where(x => OnDay(x.CreatedAt)).ToList();
        var saleIds = splits.Select(x => x.SaleId).Distinct().ToList();
        var invoices = new Dictionary<Guid, string>();
        foreach (var inv in await db.Invoices.AsNoTracking().Where(i => saleIds.Contains(i.SaleId))
                     .Select(i => new { i.SaleId, i.InvoiceNumber }).ToListAsync(ct))
            invoices.TryAdd(inv.SaleId, inv.InvoiceNumber);

        var collections = await (
            from c in db.CustomerCollections
            join cu in db.Customers on c.CustomerId equals cu.Id
            where c.TenantId == tenantId && c.ShopId == shopId && c.CollectedAt >= winFrom && c.CollectedAt <= winTo
               && (c.PaymentMode == PaymentMode.UPI || c.PaymentMode == PaymentMode.Card)
            select new { c.Id, c.CollectedAt, c.ReversedAt, c.PaymentMode, c.Amount, c.ReferenceNumber, cu.Name }
        ).ToListAsync(ct);
        collections = collections.Where(x => OnDay(x.CollectedAt)).ToList();

        var items = splits.Select(x => new TenderItem
        {
            SourceType = TenderSources.SaleTender, SourceId = x.Id, At = x.CreatedAt, PaymentMode = x.PaymentMode.ToString(),
            Amount = x.Amount, Reference = x.ReferenceNumber, Cancelled = x.VoidedAt != null,
            Document = "Bill " + invoices.GetValueOrDefault(x.SaleId, x.SaleId.ToString("N")[..8]),
        }).Concat(collections.Select(x => new TenderItem
        {
            SourceType = TenderSources.Collection, SourceId = x.Id, At = x.CollectedAt, PaymentMode = x.PaymentMode.ToString(),
            Amount = x.Amount, Reference = x.ReferenceNumber, Cancelled = x.ReversedAt != null, Document = "Customer due from " + x.Name,
        })).OrderBy(i => i.At).ToList();

        var ids = items.Select(i => i.SourceId).ToList();
        var checks = await db.TenderChecks.AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.IsCurrent && ids.Contains(t.SourceId)).ToListAsync(ct);
        var userIds = checks.Select(c => c.CheckedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        foreach (var item in items)
        {
            var check = checks.FirstOrDefault(c => c.SourceId == item.SourceId && c.SourceType == item.SourceType);
            if (check is null) continue;
            item.State = check.State.ToString();
            item.SettlementReference = check.SettlementReference;
            item.Note = check.Note;
            item.CheckedBy = names.GetValueOrDefault(check.CheckedByUserId);
            item.CheckedAt = check.CheckedAt;
        }
        return items;
    }

    /// <summary>Count and amount per state; voided sales and reversed collections are left out.</summary>
    public static List<TenderStateTotal> Totals(IEnumerable<TenderItem> items) =>
        new[] { "Recorded", "Matched", "Exception" }.Select(state =>
        {
            var rows = items.Where(i => !i.Cancelled && i.State == state).ToList();
            return new TenderStateTotal { State = state, Count = rows.Count, Amount = rows.Sum(r => r.Amount) };
        }).ToList();
}

public class GetTenders_Query : IRequest<Result<TenderList>>
{
    public Guid ShopId { get; set; }
    public DateOnly BusinessDate { get; set; }
}

public class GetTenders_Handler : IRequestHandler<GetTenders_Query, Result<TenderList>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetTenders_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<TenderList>> Handle(GetTenders_Query request, CancellationToken ct)
    {
        var denied = await DayBookAccess.CheckAsync(_db, _tenant.TenantId, _user, request.ShopId, ct);
        if (denied is not null) return Result<TenderList>.Failure(denied.Value.Message, denied.Value.Code);
        var items = await TenderBook.ListAsync(_db, _tenant.TenantId, request.ShopId, request.BusinessDate, ct);
        return Result<TenderList>.Success(new TenderList
        {
            ShopId = request.ShopId, BusinessDate = request.BusinessDate, Items = items, Totals = TenderBook.Totals(items),
        });
    }
}

public class CheckTender_Command : IRequest<Result<TenderItem>>
{
    public string SourceType { get; set; } = string.Empty;
    public Guid SourceId { get; set; }
    /// <summary>"Matched" or "Exception".</summary>
    public string State { get; set; } = string.Empty;
    public string? SettlementReference { get; set; }
    public string? Note { get; set; }

    // W4 slice 8: from the Idempotency-Key header only.
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

public class CheckTender_Handler : IRequestHandler<CheckTender_Command, Result<TenderItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public CheckTender_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<TenderItem>> Handle(CheckTender_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<TenderItem>.Failure("Only an owner or manager checks payments against the statement.", DayBookErrors.Forbidden);
        if (!Enum.TryParse<TenderCheckState>(request.State, ignoreCase: true, out var state) || !Enum.IsDefined(state))
            return Result<TenderItem>.Failure("Mark the payment Matched or Exception.", TenderErrors.Invalid);

        var reference = string.IsNullOrWhiteSpace(request.SettlementReference) ? null : request.SettlementReference.Trim();
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (state == TenderCheckState.Matched && (reference is null || reference.Length < 3 || reference.Length > 60))
            return Result<TenderItem>.Failure("Enter the reference from the bank or provider statement (3 to 60 letters).", TenderErrors.Invalid);
        if (state == TenderCheckState.Exception && (note is null || note.Length < 3))
            return Result<TenderItem>.Failure("Say what is wrong with this payment (at least 3 letters).", TenderErrors.Invalid);
        if (note is { Length: > 500 })
            return Result<TenderItem>.Failure("The note can be at most 500 letters.", TenderErrors.Invalid);
        if (state == TenderCheckState.Exception) reference = null;

        // The payment: a UPI/card split of a sale, or a UPI/card customer collection.
        Guid? shopId; PaymentMode mode; decimal amount; DateTime at;
        if (request.SourceType == TenderSources.SaleTender)
        {
            var row = await (
                from ps in _db.PaymentSplits
                join p in _db.Payments on ps.PaymentId equals p.Id
                join s in _db.Sales on p.SaleId equals s.Id
                where ps.Id == request.SourceId && s.TenantId == tenantId
                select new { s.ShopId, s.ShiftId, ps.PaymentMode, ps.Amount, s.CreatedAt }).FirstOrDefaultAsync(ct);
            if (row is null) return Result<TenderItem>.Failure("Payment not found.", TenderErrors.NotFound);
            shopId = row.ShopId;
            if (shopId is null && row.ShiftId is Guid sid)
                shopId = await _db.Shifts.AsNoTracking().Where(x => x.Id == sid).Select(x => x.ShopId).FirstOrDefaultAsync(ct);
            (mode, amount, at) = (row.PaymentMode, row.Amount, row.CreatedAt);
        }
        else if (request.SourceType == TenderSources.Collection)
        {
            var row = await _db.CustomerCollections.AsNoTracking().Where(c => c.Id == request.SourceId && c.TenantId == tenantId)
                .Select(c => new { c.ShopId, c.PaymentMode, c.Amount, c.CollectedAt }).FirstOrDefaultAsync(ct);
            if (row is null) return Result<TenderItem>.Failure("Payment not found.", TenderErrors.NotFound);
            (shopId, mode, amount, at) = (row.ShopId, row.PaymentMode, row.Amount, row.CollectedAt);
        }
        else return Result<TenderItem>.Failure("Unknown kind of payment.", TenderErrors.Invalid);

        if (shopId is not Guid shop)
            return Result<TenderItem>.Failure("This payment is not in any shop's books.", TenderErrors.NotFound);
        if (!await ShopScopeService.UserHasAsync(_db, tenantId, _user.UserId, _user.Role, shop, ShopCapability.View, ct))
            return Result<TenderItem>.Failure("You cannot see that shop.", DayBookErrors.ShopNotAllowed);
        if (mode is not (PaymentMode.UPI or PaymentMode.Card))
            return Result<TenderItem>.Failure("Only UPI and card payments are checked here; cash is counted in the drawer.", TenderErrors.Invalid);

        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<TenderItem>(
            _db, tenantId, request.OperationKey, OperationJournal.TenderCheck, OperationClaim.Fingerprint(request), ct);
        if (claimError is not null) return Result<TenderItem>.Failure(claimError, OperationClaim.KeyConflict);
        if (replay) return Result<TenderItem>.Success(stored!);
        var sourceKey = $"tender:{tenantId}:{request.SourceId}";
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({sourceKey}, 0))", ct);
        if (reference is not null)
        {
            var refKey = $"tenderref:{tenantId}:{reference.ToLowerInvariant()}";
            await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({refKey}, 0))", ct);
            var lowered = reference.ToLower();
            var usedElsewhere = await _db.TenderChecks.AsNoTracking().AnyAsync(t =>
                t.TenantId == tenantId && t.IsCurrent && t.State == TenderCheckState.Matched
                && t.SourceId != request.SourceId && t.SettlementReference != null && t.SettlementReference.ToLower() == lowered, ct);
            if (usedElsewhere)
                return Result<TenderItem>.Failure($"Statement reference {reference} is already matched to another payment.", TenderErrors.ReferenceUsed);
        }

        var current = await _db.TenderChecks.AsNoTracking()
            .FirstOrDefaultAsync(t => t.TenantId == tenantId && t.IsCurrent && t.SourceType == request.SourceType && t.SourceId == request.SourceId, ct);
        if (current is not null && current.State == state && current.SettlementReference == reference && current.Note == note)
            return Result<TenderItem>.Failure($"This payment is already marked {state}.", TenderErrors.Unchanged);
        if (current is not null)
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE tender_checks SET ""IsCurrent"" = false, ""UpdatedAt"" = {DateTime.UtcNow} WHERE ""Id"" = {current.Id}", ct);

        var check = new TenderCheck
        {
            TenantId = tenantId, SourceType = request.SourceType, SourceId = request.SourceId, ShopId = shop, PaymentMode = mode,
            Amount = amount, State = state, SettlementReference = reference, Note = note, CheckedByUserId = _user.UserId,
            CheckedAt = DateTime.UtcNow, SupersedesCheckId = current?.Id, IsCurrent = true,
        };
        _db.TenderChecks.Add(check);
        _audit.LogInTransaction(AuditAction.TenderChecked, "TenderCheck",
            $"{mode} payment {amount:0.00} ({request.SourceType} {request.SourceId}) marked {state}" +
            (reference is null ? "" : $", statement reference {reference}") + (current is null ? "." : $" (was {current.State})."), check.Id);
        await _db.SaveChangesAsync(ct);
        var by = await _db.Users.AsNoTracking().Where(u => u.Id == _user.UserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        var item = new TenderItem
        {
            SourceType = request.SourceType, SourceId = request.SourceId, At = at, PaymentMode = mode.ToString(), Amount = amount,
            State = state.ToString(), SettlementReference = reference, Note = note, CheckedBy = by, CheckedAt = check.CheckedAt,
        };
        await OperationClaim.StoreAsync(_db, tenantId, request.OperationKey, item, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<TenderItem>.Success(item);
    }
}
