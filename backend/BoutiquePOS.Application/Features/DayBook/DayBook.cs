using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Shifts;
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

// W4 slice 4 (NR-18, NR-16, NR-17, CTL-04; check W4-03): the printable DayBook of one shop for one business day.
//
// Three money groups are kept apart:
//   - drawer (cash only): opening float, cash sales, cash refunds, old dues taken in cash, supplier payments in
//     cash, cash expenses, other paid in / paid out -> expected cash; counted cash and variance from the shift
//     closes of that day;
//   - non-cash (UPI, card, store credit / exchange): shown, never added to the drawer;
//   - credit: sales the customer still owes (customer ledger), shown, not money received.
// Each row is put on the business day of its own time (the approved cutoff rule, BusinessDayResolver), the
// same rule the C4 daily reconciliation uses. Cash rows belong to the shop through their shift; other rows
// through their own shop. Nothing is balanced: a variance stays a variance.
//
// Closing a day writes a new version (DayBookClose) with the lines as they were. Anything recorded for that
// day after the latest close is listed as a late posting, and every line that differs from the closed version
// is listed as a change. Closing again needs a note and makes the next version; old versions stay.

public static class DayBookErrors
{
    public const string Forbidden = "daybook_forbidden";
    public const string ShopNotAllowed = "shop_not_allowed";
    public const string ShiftOpen = "shift_open";
    public const string NoteRequired = "note_required";
    public const string Future = "future_day";
}

public class DayBookLine
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public decimal Amount { get; set; }
}

public class DayBookShift
{
    public Guid ShiftId { get; set; }
    public string Cashier { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public decimal OpeningFloat { get; set; }
    public int? CloseVersion { get; set; }
    public DateTime? ClosedAt { get; set; }
    public decimal? ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? Variance { get; set; }
    public string? VarianceReason { get; set; }
    public List<DenominationCount>? Denominations { get; set; }   // W4 slice 5: note-by-note count, if entered
}

public class DayBookCloseItem
{
    public Guid CloseId { get; set; }
    public int Version { get; set; }
    public DateTime ClosedAt { get; set; }
    public string ClosedBy { get; set; } = string.Empty;
    public string? Note { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? Variance { get; set; }
}

public class DayBookLatePosting
{
    public string Kind { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime At { get; set; }
}

public class DayBookChange
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public decimal AtClose { get; set; }
    public decimal Now { get; set; }
}

public class DayBookReport
{
    public Guid ShopId { get; set; }
    public string ShopCode { get; set; } = string.Empty;
    public string ShopName { get; set; } = string.Empty;
    public Guid? LegalEntityId { get; set; }
    public string LegalEntityName { get; set; } = string.Empty;
    public DateOnly BusinessDate { get; set; }
    public string TimezoneId { get; set; } = string.Empty;
    public TimeSpan CutoffLocal { get; set; }
    public DateTime GeneratedAt { get; set; }

    /// <summary>Open (never closed), Closed (matches the latest version) or ChangedAfterClose.</summary>
    public string Status { get; set; } = "Open";

    public List<DayBookLine> Drawer { get; set; } = new();
    public List<DayBookLine> NonCash { get; set; } = new();
    public List<DayBookLine> Credit { get; set; } = new();
    public decimal ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? Variance { get; set; }
    public int OpenShifts { get; set; }

    public List<DayBookShift> Shifts { get; set; } = new();
    public List<ExpenseItem> Expenses { get; set; } = new();
    public List<DayBookCloseItem> Closes { get; set; } = new();
    public List<DayBookLatePosting> LatePostings { get; set; } = new();
    public List<DayBookChange> Changes { get; set; } = new();

    /// <summary>W4 slice 5: UPI/card payments of the day by check state (Recorded = not checked against a statement).</summary>
    public List<TenderStateTotal> Tenders { get; set; } = new();

    internal Dictionary<string, decimal> Totals() =>
        Drawer.Concat(NonCash).Concat(Credit).ToDictionary(l => l.Key, l => l.Amount);
}

internal static class DayBookAccess
{
    /// <summary>Owner or manager who can see the shop; null when allowed.</summary>
    public static async Task<(string Message, string Code)?> CheckAsync(
        IAppDbContext db, Guid tenantId, ICurrentUserContext user, Guid shopId, CancellationToken ct)
    {
        if (!RoleNames.IsManagerOrAbove(user.Role))
            return ("Only an owner or manager can see or close the DayBook.", DayBookErrors.Forbidden);
        if (!await ShopScopeService.UserHasAsync(db, tenantId, user.UserId, user.Role, shopId, ShopCapability.View, ct))
            return ("You cannot see that shop.", DayBookErrors.ShopNotAllowed);
        return null;
    }
}

public static class DayBookBuilder
{
    public static async Task<DayBookReport> BuildAsync(IAppDbContext db, Guid tenantId, Guid shopId, DateOnly date, CancellationToken ct)
    {
        var config = await db.ShopConfigurations.AsNoTracking().FirstOrDefaultAsync(c => c.TenantId == tenantId, ct) ?? new ShopConfiguration();
        var shop = await db.Shops.AsNoTracking().FirstAsync(s => s.TenantId == tenantId && s.Id == shopId, ct);
        var entityName = await db.LegalEntities.AsNoTracking().Where(e => e.Id == shop.LegalEntityId).Select(e => e.Name).FirstOrDefaultAsync(ct);

        var report = new DayBookReport
        {
            ShopId = shop.Id, ShopCode = shop.Code, ShopName = shop.Name, LegalEntityId = shop.LegalEntityId,
            LegalEntityName = entityName ?? string.Empty, BusinessDate = date, TimezoneId = config.TimezoneId,
            CutoffLocal = config.BusinessDayCutoffLocal, GeneratedAt = DateTime.UtcNow,
        };

        bool OnDay(DateTime at) => BusinessDayResolver.GetBusinessDate(at, config) == date;
        var winFrom = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue).AddDays(-2), DateTimeKind.Utc);
        var winTo = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MaxValue).AddDays(2), DateTimeKind.Utc);

        var shopShiftIds = await db.Shifts.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.ShopId == shopId).Select(s => s.Id).ToListAsync(ct);
        var dayShifts = await db.Shifts.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.ShopId == shopId && s.BusinessDate == date)
            .OrderBy(s => s.OpenedAt).ToListAsync(ct);

        // --- Sales by tender (voided sales excluded, as in C4: the void paid the money back) ---
        var sales = await (
            from ps in db.PaymentSplits
            join p in db.Payments on ps.PaymentId equals p.Id
            join s in db.Sales on p.SaleId equals s.Id
            where s.TenantId == tenantId && s.CreatedAt >= winFrom && s.CreatedAt <= winTo
               && (s.ShopId == shopId || (s.ShiftId != null && shopShiftIds.Contains(s.ShiftId.Value)))
            select new { s.Id, s.CreatedAt, s.VoidedAt, ps.PaymentMode, ps.Amount }
        ).AsNoTracking().ToListAsync(ct);
        var daySales = sales.Where(s => OnDay(s.CreatedAt)).ToList();
        var liveSales = daySales.Where(s => s.VoidedAt == null).ToList();
        decimal SalesBy(params PaymentMode[] modes) => liveSales.Where(s => modes.Contains(s.PaymentMode)).Sum(s => s.Amount);

        // --- Credit sales: what customers owe from this shop's sales today (sale debit less voids, and less
        //     dues lowered by returns of unpaid goods - W5.1-0c, F-47) ---
        var credit = await db.CustomerLedgers.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.ShopId == shopId
                     && (l.ReferenceType == "Sale" || l.ReferenceType == "SaleVoid"
                         || l.ReferenceType == BoutiquePOS.Application.Features.Returns.Common.CreditReturnRule.LedgerReferenceType)
                     && l.PostedAt >= winFrom && l.PostedAt <= winTo)
            .Select(l => new { l.PostedAt, l.AmountDelta }).ToListAsync(ct);
        var creditSales = credit.Where(l => OnDay(l.PostedAt)).Sum(l => l.AmountDelta);

        // --- Refunds (confirmed), through this shop's shifts ---
        var refunds = await db.RefundTransactions.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.ConfirmationStatus == RefundConfirmationStatus.Confirmed
                     && r.ShiftId != null && shopShiftIds.Contains(r.ShiftId.Value)
                     && r.RefundedAt >= winFrom && r.RefundedAt <= winTo)
            .Select(r => new { r.RefundedAt, r.RefundMode, r.RefundAmount }).ToListAsync(ct);
        var dayRefunds = refunds.Where(r => OnDay(r.RefundedAt)).ToList();

        // --- Old dues collected (reversed collections drop out, as in C4) ---
        var collections = await db.CustomerCollections.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.ShopId == shopId
                     && ((c.CollectedAt >= winFrom && c.CollectedAt <= winTo) || (c.ReversedAt >= winFrom && c.ReversedAt <= winTo)))
            .Select(c => new { c.CollectedAt, c.ReversedAt, c.PaymentMode, c.Amount, c.ReferenceNumber }).ToListAsync(ct);
        var dayCollections = collections.Where(c => OnDay(c.CollectedAt)).ToList();
        var liveCollections = dayCollections.Where(c => c.ReversedAt == null).ToList();

        // --- Supplier payments (reversed payments drop out) ---
        var supplierPayments = await db.SupplierPayments.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.ShopId == shopId && p.PostedAt >= winFrom && p.PostedAt <= winTo)
            .Select(p => new { p.PostedAt, p.ReversedAt, p.PaymentMode, p.Amount, p.Reference }).ToListAsync(ct);
        var dayPayments = supplierPayments.Where(p => OnDay(p.PostedAt)).ToList();
        var livePayments = dayPayments.Where(p => p.ReversedAt == null).ToList();

        // --- Expenses ---
        var expenses = await ExpenseMap.ListAsync(db, tenantId, shopId, date, ct);
        var expenseMovementIds = await db.Expenses.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.CashMovementId != null && e.ShopId == shopId)
            .Select(e => e.CashMovementId!.Value).ToListAsync(ct);

        // --- Other paid in / paid out (manual movements of this shop's shifts, cash expenses left out) ---
        var movements = await db.CashMovements.AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.BusinessDate == date && shopShiftIds.Contains(m.ShiftId)
                     && !expenseMovementIds.Contains(m.Id))
            .Select(m => new { m.Type, m.Amount, m.Reason, m.ReasonDetail, m.CreatedAt }).ToListAsync(ct);

        var openingFloat = dayShifts.Sum(s => s.OpeningFloat);
        var cashSales = SalesBy(PaymentMode.Cash);
        var cashRefunds = dayRefunds.Where(r => r.RefundMode == PaymentMode.Cash).Sum(r => r.RefundAmount);
        var duesCash = liveCollections.Where(c => c.PaymentMode == PaymentMode.Cash).Sum(c => c.Amount);
        var supplierCash = livePayments.Where(p => p.PaymentMode == PaymentMode.Cash).Sum(p => p.Amount);
        var expensesCash = expenses.Where(e => e.FromDrawer).Sum(e => e.Amount);
        var paidIn = movements.Where(m => m.Type == CashMovementType.PaidIn).Sum(m => m.Amount);
        var paidOut = movements.Where(m => m.Type == CashMovementType.PaidOut).Sum(m => m.Amount);
        var expected = openingFloat + cashSales - cashRefunds + duesCash - supplierCash - expensesCash + paidIn - paidOut;

        void Add(List<DayBookLine> list, string key, string label, decimal amount) =>
            list.Add(new DayBookLine { Key = key, Label = label, Amount = amount });

        Add(report.Drawer, "OpeningFloat", "Opening float", openingFloat);
        Add(report.Drawer, "CashSales", "Cash sales", cashSales);
        Add(report.Drawer, "CashRefunds", "Cash refunds paid", cashRefunds);
        Add(report.Drawer, "OldDuesCash", "Customer dues collected in cash", duesCash);
        Add(report.Drawer, "SupplierPaymentsCash", "Supplier payments in cash", supplierCash);
        Add(report.Drawer, "ExpensesCash", "Expenses paid in cash", expensesCash);
        Add(report.Drawer, "PaidIn", "Other cash paid in", paidIn);
        Add(report.Drawer, "PaidOut", "Other cash paid out", paidOut);
        Add(report.Drawer, "ExpectedCash", "Expected cash in drawer", expected);

        Add(report.NonCash, "SalesUpi", "Sales by UPI", SalesBy(PaymentMode.UPI));
        Add(report.NonCash, "SalesCard", "Sales by card", SalesBy(PaymentMode.Card));
        Add(report.NonCash, "SalesCredits", "Sales by store credit / exchange", SalesBy(PaymentMode.StoreCredit, PaymentMode.ExchangeCredit));
        Add(report.NonCash, "RefundsNonCash", "Refunds not in cash", dayRefunds.Where(r => r.RefundMode != PaymentMode.Cash).Sum(r => r.RefundAmount));
        Add(report.NonCash, "OldDuesNonCash", "Customer dues collected by UPI / card", liveCollections.Where(c => c.PaymentMode != PaymentMode.Cash).Sum(c => c.Amount));
        Add(report.NonCash, "SupplierPaymentsNonCash", "Supplier payments by UPI / card / bank", livePayments.Where(p => p.PaymentMode != PaymentMode.Cash).Sum(p => p.Amount));
        Add(report.NonCash, "ExpensesNonCash", "Expenses paid by UPI / card", expenses.Where(e => !e.FromDrawer).Sum(e => e.Amount));

        Add(report.Credit, "CreditSales", "Sales on credit today (added to customer accounts)", creditSales);

        report.ExpectedCash = expected;
        report.Expenses = expenses;

        // --- Shifts of the day and their (latest) close ---
        var closeIds = dayShifts.Where(s => s.CurrentCloseId != null).Select(s => s.CurrentCloseId!.Value).ToList();
        var shiftCloses = await db.ShiftCloses.AsNoTracking().Where(c => closeIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var dayShiftIds = dayShifts.Select(s => s.Id).ToList();
        var allShiftCloses = await db.ShiftCloses.AsNoTracking().Where(c => dayShiftIds.Contains(c.ShiftId))
            .Select(c => new { c.ShiftId, c.Version, c.ClosedAt, c.CountedCash }).ToListAsync(ct);
        var cashierIds = dayShifts.Select(s => s.CashierUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => cashierIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        foreach (var s in dayShifts)
        {
            ShiftClose? c = s.CurrentCloseId is Guid cid && shiftCloses.TryGetValue(cid, out var found) ? found : null;
            var open = s.Status == ShiftStatus.Open;
            report.Shifts.Add(new DayBookShift
            {
                ShiftId = s.Id, Cashier = names.GetValueOrDefault(s.CashierUserId, string.Empty),
                Status = open ? "Open" : "Closed", OpeningFloat = s.OpeningFloat,
                CloseVersion = open ? null : c?.Version, ClosedAt = open ? null : c?.ClosedAt,
                ExpectedCash = open ? null : c?.ExpectedCash, CountedCash = open ? null : c?.CountedCash,
                Variance = open ? null : c?.Variance, VarianceReason = open ? null : c?.VarianceReason,
                Denominations = open ? null : CashCount.FromJson(c?.DenominationsJson),
            });
        }
        report.OpenShifts = report.Shifts.Count(s => s.Status == "Open");
        if (report.Shifts.Count > 0 && report.OpenShifts == 0)
        {
            report.CountedCash = report.Shifts.Sum(s => s.CountedCash ?? 0m);
            report.Variance = report.CountedCash - expected;
        }

        report.Tenders = TenderBook.Totals(await TenderBook.ListAsync(db, tenantId, shopId, date, ct));

        // --- Closes of the day, newest last; late postings and changes against the latest ---
        var closes = await db.DayBookCloses.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.ShopId == shopId && c.BusinessDate == date)
            .OrderBy(c => c.Version).ToListAsync(ct);
        var closerIds = closes.Select(c => c.ClosedByUserId).Distinct().ToList();
        var closers = await db.Users.AsNoTracking().Where(u => closerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        report.Closes = closes.Select(c => new DayBookCloseItem
        {
            CloseId = c.Id, Version = c.Version, ClosedAt = c.ClosedAt, ClosedBy = closers.GetValueOrDefault(c.ClosedByUserId, string.Empty),
            Note = c.Note, ExpectedCash = c.ExpectedCash, CountedCash = c.CountedCash, Variance = c.Variance,
        }).ToList();

        var latest = closes.LastOrDefault();
        if (latest is not null)
        {
            var t = latest.ClosedAt;
            var late = report.LatePostings;
            void Late(string kind, string detail, decimal amount, DateTime at) =>
                late.Add(new DayBookLatePosting { Kind = kind, Detail = detail, Amount = amount, At = at });

            foreach (var g in daySales.Where(x => x.CreatedAt > t).GroupBy(x => x.Id))
                Late("Sale", string.Join(", ", g.Select(x => $"{x.PaymentMode} {x.Amount:0.00}")), g.Sum(x => x.Amount), g.First().CreatedAt);
            foreach (var g in daySales.Where(x => x.VoidedAt > t).GroupBy(x => x.Id))
                Late("Sale voided", "Sale of this day voided", -g.Sum(x => x.Amount), g.First().VoidedAt!.Value);
            foreach (var r in dayRefunds.Where(x => x.RefundedAt > t))
                Late("Refund", r.RefundMode.ToString(), -r.RefundAmount, r.RefundedAt);
            foreach (var c in dayCollections.Where(x => x.CollectedAt > t))
                Late("Old due collected", $"{c.PaymentMode} {c.ReferenceNumber}".Trim(), c.Amount, c.CollectedAt);
            foreach (var c in dayCollections.Where(x => x.ReversedAt > t))
                Late("Collection reversed", $"{c.PaymentMode} {c.ReferenceNumber}".Trim(), -c.Amount, c.ReversedAt!.Value);
            foreach (var p in dayPayments.Where(x => x.PostedAt > t))
                Late("Supplier payment", $"{p.PaymentMode} {p.Reference}".Trim(), -p.Amount, p.PostedAt);
            foreach (var p in dayPayments.Where(x => x.ReversedAt > t))
                Late("Supplier payment reversed", $"{p.PaymentMode} {p.Reference}".Trim(), p.Amount, p.ReversedAt!.Value);
            foreach (var e in expenses.Where(x => x.RecordedAt > t))
                Late("Expense", $"{e.Category} ({e.PaymentMode})", -e.Amount, e.RecordedAt);
            foreach (var m in movements.Where(x => x.CreatedAt > t))
                Late(m.Type == CashMovementType.PaidIn ? "Cash paid in" : "Cash paid out", m.ReasonDetail ?? m.Reason.ToString(),
                    m.Type == CashMovementType.PaidIn ? m.Amount : -m.Amount, m.CreatedAt);
            foreach (var c in allShiftCloses.Where(x => x.ClosedAt > t))
                Late("Shift closed", $"Shift close version {c.Version}", c.CountedCash, c.ClosedAt);
            late.Sort((a, b) => a.At.CompareTo(b.At));

            var atClose = JsonSerializer.Deserialize<Dictionary<string, decimal>>(latest.TotalsJson) ?? new();
            foreach (var line in report.Drawer.Concat(report.NonCash).Concat(report.Credit))
            {
                var before = atClose.GetValueOrDefault(line.Key, 0m);
                if (before != line.Amount)
                    report.Changes.Add(new DayBookChange { Key = line.Key, Label = line.Label, AtClose = before, Now = line.Amount });
            }
            if (latest.CountedCash != report.CountedCash)
                report.Changes.Add(new DayBookChange { Key = "CountedCash", Label = "Counted cash", AtClose = latest.CountedCash ?? 0m, Now = report.CountedCash ?? 0m });

            report.Status = late.Count == 0 && report.Changes.Count == 0 ? "Closed" : "ChangedAfterClose";
        }
        return report;
    }

    internal static string Snapshot(DayBookReport r) => JsonSerializer.Serialize(r.Totals());
}

public class GetDayBook_Query : IRequest<Result<DayBookReport>>
{
    public Guid ShopId { get; set; }
    public DateOnly BusinessDate { get; set; }
}

public class GetDayBook_Handler : IRequestHandler<GetDayBook_Query, Result<DayBookReport>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetDayBook_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<DayBookReport>> Handle(GetDayBook_Query request, CancellationToken ct)
    {
        var denied = await DayBookAccess.CheckAsync(_db, _tenant.TenantId, _user, request.ShopId, ct);
        if (denied is not null) return Result<DayBookReport>.Failure(denied.Value.Message, denied.Value.Code);
        return Result<DayBookReport>.Success(await DayBookBuilder.BuildAsync(_db, _tenant.TenantId, request.ShopId, request.BusinessDate, ct));
    }
}

public class CloseDayBook_Command : IRequest<Result<DayBookReport>>
{
    public Guid ShopId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public string? Note { get; set; }

    // W4 slice 8: from the Idempotency-Key header only.
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

public class CloseDayBook_Handler : IRequestHandler<CloseDayBook_Command, Result<DayBookReport>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public CloseDayBook_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<DayBookReport>> Handle(CloseDayBook_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var denied = await DayBookAccess.CheckAsync(_db, tenantId, _user, request.ShopId, ct);
        if (denied is not null) return Result<DayBookReport>.Failure(denied.Value.Message, denied.Value.Code);

        var config = await _db.ShopConfigurations.AsNoTracking().FirstOrDefaultAsync(c => c.TenantId == tenantId, ct) ?? new ShopConfiguration();
        if (request.BusinessDate > BusinessDayResolver.GetBusinessDate(DateTime.UtcNow, config))
            return Result<DayBookReport>.Failure("This business day has not started yet.", DayBookErrors.Future);

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > 500 })
            return Result<DayBookReport>.Failure("The note can be at most 500 letters.", DayBookErrors.NoteRequired);

        await using var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        // One close of a shop's day at a time (the unique version index is the last guard).
        var lockKey = $"daybook:{tenantId}:{request.ShopId}:{request.BusinessDate:yyyy-MM-dd}";
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);

        // W4 slice 8: the same key and request returns the first close; a second version is never made by a retry.
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<DayBookReport>(
            _db, tenantId, request.OperationKey, OperationJournal.DayBookClose, OperationClaim.Fingerprint(request), ct);
        if (claimError is not null) return Result<DayBookReport>.Failure(claimError, OperationClaim.KeyConflict);
        if (replay) return Result<DayBookReport>.Success(stored!);

        var book = await DayBookBuilder.BuildAsync(_db, tenantId, request.ShopId, request.BusinessDate, ct);
        if (book.OpenShifts > 0)
            return Result<DayBookReport>.Failure(
                $"Close every shift of this day first ({book.OpenShifts} still open).", DayBookErrors.ShiftOpen);

        var latest = await _db.DayBookCloses.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.ShopId == request.ShopId && c.BusinessDate == request.BusinessDate)
            .OrderByDescending(c => c.Version).FirstOrDefaultAsync(ct);
        if (latest is not null && (note is null || note.Length < 3))
            return Result<DayBookReport>.Failure(
                $"This day was already closed (version {latest.Version}). Give a note to close it again.", DayBookErrors.NoteRequired);

        var close = new DayBookClose
        {
            TenantId = tenantId,
            ShopId = request.ShopId,
            LegalEntityId = book.LegalEntityId,
            BusinessDate = request.BusinessDate,
            Version = (latest?.Version ?? 0) + 1,
            ClosedAt = DateTime.UtcNow,
            ClosedByUserId = _user.UserId,
            Note = note,
            SupersedesCloseId = latest?.Id,
            ExpectedCash = book.ExpectedCash,
            CountedCash = book.CountedCash,
            Variance = book.Variance,
            TotalsJson = DayBookBuilder.Snapshot(book),
        };
        _db.DayBookCloses.Add(close);
        _audit.LogInTransaction(AuditAction.DayBookClosed, "DayBookClose",
            $"DayBook of shop {request.ShopId} for {request.BusinessDate:yyyy-MM-dd} closed, version {close.Version}. " +
            $"Expected {close.ExpectedCash:0.00}, counted {close.CountedCash?.ToString("0.00") ?? "-"}, variance {close.Variance?.ToString("0.00") ?? "-"}.",
            close.Id);
        await _db.SaveChangesAsync(ct);
        var result = await DayBookBuilder.BuildAsync(_db, tenantId, request.ShopId, request.BusinessDate, ct);
        await OperationClaim.StoreAsync(_db, tenantId, request.OperationKey, result, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<DayBookReport>.Success(result);
    }
}
