using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierBills;

// W3 slice 4 (NR-12, NR-17; check W3-02): supplier purchase terms, later cash discount and its
// reversal, and the settlement view of one bill.
//   - Terms (credit days, cash-discount % and days) are recorded per supplier and frozen on each bill
//     when it posts (SupplierTerms.FreezeAsync); changing terms never changes old bills.
//   - A cash discount is typed as agreed with the supplier (how it is worked out and booked is DEC-04f,
//     open): it reduces the amount owed once on the supplier ledger, never the bill and never stock cost.
//     One posted cash discount per bill (row lock + unique index); a key makes a retry replay.
//   - A reversal adds the amount back once: the discount row is locked, a second reversal is refused,
//     and a retry with the same key replays. History is kept (status Reversed, two ledger rows).
public static class SupplierSettlementErrors
{
    public const string Invalid = "settlement_invalid";
    public const string NotFound = "not_found";
    public const string NotPosted = "bill_not_posted";
    public const string AlreadyDiscounted = "cash_discount_exists";
    public const string AlreadyReversed = "cash_discount_already_reversed";
    public const string KeyConflict = "operation_key_conflict";
}

internal static class SettlementKeys
{
    public static async Task<(bool Claimed, string? StoredJson, bool Conflict)> ClaimAsync(
        IAppDbContext db, Guid tenantId, string key, string type, string fingerprint, CancellationToken ct)
    {
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
            VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {key}, {type}, {fingerprint}, {string.Empty})
            ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", ct);
        if (claimed == 1) return (true, null, false);
        var existing = await db.PostedOperations.AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.OperationKey == key)
            .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
            .FirstAsync(ct);
        return existing.OperationType != type || existing.RequestFingerprint != fingerprint
            ? (false, null, true)
            : (false, existing.ResponseJson, false);
    }

    public static Task StoreAsync(IAppDbContext db, Guid tenantId, string key, object response, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE posted_operations SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
            WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {key}", ct);

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static DateOnly TodayIndia() => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time")));
}

// ── Supplier terms ─────────────────────────────────────────────────────────────────────────────

public class SupplierTerms_Response
{
    public Guid SupplierId { get; set; }
    public int? CreditDays { get; set; }
    public decimal? CashDiscountPercent { get; set; }
    public int? CashDiscountDays { get; set; }
}

public class GetSupplierTerms_Query : IRequest<Result<SupplierTerms_Response>>
{
    public Guid SupplierId { get; set; }
}

public class GetSupplierTerms_Handler : IRequestHandler<GetSupplierTerms_Query, Result<SupplierTerms_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public GetSupplierTerms_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<SupplierTerms_Response>> Handle(GetSupplierTerms_Query q, CancellationToken ct)
    {
        var terms = await _db.Suppliers.AsNoTracking()
            .Where(s => s.TenantId == _tenant.TenantId && s.Id == q.SupplierId)
            .Select(s => new SupplierTerms_Response { SupplierId = s.Id, CreditDays = s.CreditDays, CashDiscountPercent = s.CashDiscountPercent, CashDiscountDays = s.CashDiscountDays })
            .FirstOrDefaultAsync(ct);
        return terms is null
            ? Result<SupplierTerms_Response>.Failure("Supplier not found.", SupplierSettlementErrors.NotFound)
            : Result<SupplierTerms_Response>.Success(terms);
    }
}

public class SetSupplierTerms_Command : IRequest<Result<SupplierTerms_Response>>
{
    public Guid SupplierId { get; set; }
    public int? CreditDays { get; set; }
    public decimal? CashDiscountPercent { get; set; }
    public int? CashDiscountDays { get; set; }
}

public class SetSupplierTerms_Handler : IRequestHandler<SetSupplierTerms_Command, Result<SupplierTerms_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;
    public SetSupplierTerms_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    { _db = db; _tenant = tenant; _user = user; _audit = audit; }

    public async Task<Result<SupplierTerms_Response>> Handle(SetSupplierTerms_Command c, CancellationToken ct)
    {
        static Result<SupplierTerms_Response> Fail(string m) => Result<SupplierTerms_Response>.Failure(m, SupplierSettlementErrors.Invalid);
        if (c.CreditDays is < 0 or > 365) return Fail("Credit days must be from 0 to 365.");
        if (c.CashDiscountPercent is < 0m or > 100m || (c.CashDiscountPercent is decimal p && decimal.Round(p, 2) != p))
            return Fail("Cash discount % must be from 0 to 100 (2 decimals).");
        if (c.CashDiscountDays is < 0 or > 365) return Fail("Cash discount days must be from 0 to 365.");
        if ((c.CashDiscountPercent is > 0m) != c.CashDiscountDays.HasValue)
            return Fail("Give both the cash discount % and the number of days it is allowed, or neither.");

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.TenantId == _tenant.TenantId && s.Id == c.SupplierId, ct);
        if (supplier is null) return Result<SupplierTerms_Response>.Failure("Supplier not found.", SupplierSettlementErrors.NotFound);

        var before = $"credit {supplier.CreditDays?.ToString() ?? "-"} days, cash discount {supplier.CashDiscountPercent?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-"}% within {supplier.CashDiscountDays?.ToString() ?? "-"} days";
        supplier.CreditDays = c.CreditDays;
        supplier.CashDiscountPercent = c.CashDiscountPercent is > 0m ? c.CashDiscountPercent : null;
        supplier.CashDiscountDays = c.CashDiscountPercent is > 0m ? c.CashDiscountDays : null;
        supplier.UpdatedByUserId = _user.UserId;
        supplier.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        var after = $"credit {supplier.CreditDays?.ToString() ?? "-"} days, cash discount {supplier.CashDiscountPercent?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-"}% within {supplier.CashDiscountDays?.ToString() ?? "-"} days";
        await _audit.LogAsync(AuditAction.SupplierUpdated, "Supplier", $"Purchase terms of {supplier.Name} changed from {before} to {after}.", supplier.Id, ct);

        return Result<SupplierTerms_Response>.Success(new SupplierTerms_Response
        {
            SupplierId = supplier.Id, CreditDays = supplier.CreditDays, CashDiscountPercent = supplier.CashDiscountPercent, CashDiscountDays = supplier.CashDiscountDays,
        });
    }
}

// ── Cash discount ──────────────────────────────────────────────────────────────────────────────

public class SupplierCashDiscount_Response
{
    public Guid CashDiscountId { get; set; }
    public Guid SupplierBillId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public DateOnly DiscountDate { get; set; }
    public decimal Amount { get; set; }
    public bool WithinTerms { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsReplay { get; set; }
}

public class PostSupplierCashDiscount_Command : IRequest<Result<SupplierCashDiscount_Response>>
{
    public string? OperationKey { get; set; }   // from the Idempotency-Key header
    public Guid SupplierBillId { get; set; }
    public DateOnly DiscountDate { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
}

public class PostSupplierCashDiscount_Handler : IRequestHandler<PostSupplierCashDiscount_Command, Result<SupplierCashDiscount_Response>>
{
    public const string OperationTypeName = "SupplierCashDiscount";
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    public PostSupplierCashDiscount_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<SupplierCashDiscount_Response>> Handle(PostSupplierCashDiscount_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<SupplierCashDiscount_Response> Fail(string m, string code) => Result<SupplierCashDiscount_Response>.Failure(m, code);

        var key = c.OperationKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 64)
            return Fail("An Idempotency-Key header (up to 64 characters) is required.", SupplierSettlementErrors.Invalid);
        if (c.Amount <= 0m || decimal.Round(c.Amount, 2) != c.Amount)
            return Fail("The cash discount must be above zero (2 decimals).", SupplierSettlementErrors.Invalid);
        if (c.DiscountDate == default || c.DiscountDate > SettlementKeys.TodayIndia())
            return Fail("The discount date is needed and cannot be in the future.", SupplierSettlementErrors.Invalid);
        var reference = string.IsNullOrWhiteSpace(c.Reference) ? null : c.Reference.Trim();
        if (reference is { Length: > 100 }) return Fail("Reference can be up to 100 characters.", SupplierSettlementErrors.Invalid);

        var fingerprint = SettlementKeys.Hash($"{c.SupplierBillId:D}|{c.DiscountDate:yyyy-MM-dd}|{c.Amount.ToString("0.00", CultureInfo.InvariantCulture)}|{JsonSerializer.Serialize(reference)}");
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var claim = await SettlementKeys.ClaimAsync(_db, tenantId, key, OperationTypeName, fingerprint, ct);
        if (claim.Conflict) return Fail("This Idempotency-Key was already used with a different request.", SupplierSettlementErrors.KeyConflict);
        if (!claim.Claimed)
        {
            var replay = JsonSerializer.Deserialize<SupplierCashDiscount_Response>(claim.StoredJson!)
                ?? throw new InvalidOperationException("Stored cash discount result could not be read.");
            replay.IsReplay = true;
            return Result<SupplierCashDiscount_Response>.Success(replay);
        }

        // Lock the bill: two cash discounts on one bill at once wait for each other.
        var bill = await _db.SupplierBills
            .FromSqlInterpolated($@"SELECT * FROM supplier_bills WHERE ""TenantId"" = {tenantId} AND ""Id"" = {c.SupplierBillId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);
        if (bill is null) return Fail("Supplier bill not found.", SupplierSettlementErrors.NotFound);
        if (bill.State != SupplierBillState.Posted)
            return Fail("A cash discount can only be given on a posted bill.", SupplierSettlementErrors.NotPosted);
        if (c.DiscountDate < bill.BillDate)
            return Fail("The discount date cannot be before the bill date.", SupplierSettlementErrors.Invalid);
        if (c.Amount > bill.GrandTotal)
            return Fail("The cash discount cannot be more than the bill total.", SupplierSettlementErrors.Invalid);
        if (await _db.SupplierCashDiscounts.AnyAsync(d => d.TenantId == tenantId && d.SupplierBillId == bill.Id && d.Status == SupplierCashDiscountStatus.Posted, ct))
            return Fail("This bill already has a cash discount. Reverse it first to give a different one.", SupplierSettlementErrors.AlreadyDiscounted);

        var now = DateTime.UtcNow;
        var discount = new SupplierCashDiscount
        {
            TenantId = tenantId, SupplierId = bill.SupplierId, SupplierBillId = bill.Id,
            DiscountDate = c.DiscountDate, Amount = c.Amount, Reference = reference,
            WithinTerms = bill.CashDiscountUntil is DateOnly until && c.DiscountDate <= until,
            Status = SupplierCashDiscountStatus.Posted, PostedByUserId = _user.UserId, PostedAt = now, CreatedAt = now,
        };
        _db.SupplierCashDiscounts.Add(discount);
        _db.SupplierLedgers.Add(new SupplierLedger
        {
            TenantId = tenantId, SupplierId = bill.SupplierId, MovementType = SupplierLedgerMovementType.CashDiscount,
            ReferenceId = discount.Id, AmountDelta = -c.Amount, BalanceAfter = 0m,
            Reason = $"Cash discount on bill {bill.BillNumber}{(discount.WithinTerms ? "" : " (outside the agreed period)")}",
            CreatedByUserId = _user.UserId, OccurredAt = now, CreatedAt = now,
        });
        await _db.SaveChangesAsync(ct);

        var response = new SupplierCashDiscount_Response
        {
            CashDiscountId = discount.Id, SupplierBillId = bill.Id, BillNumber = bill.BillNumber, DiscountDate = discount.DiscountDate,
            Amount = discount.Amount, WithinTerms = discount.WithinTerms, Status = discount.Status.ToString(),
        };
        await SettlementKeys.StoreAsync(_db, tenantId, key, response, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<SupplierCashDiscount_Response>.Success(response);
    }
}

public class ReverseSupplierCashDiscount_Command : IRequest<Result<SupplierCashDiscount_Response>>
{
    public string? OperationKey { get; set; }   // from the Idempotency-Key header
    public Guid CashDiscountId { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class ReverseSupplierCashDiscount_Handler : IRequestHandler<ReverseSupplierCashDiscount_Command, Result<SupplierCashDiscount_Response>>
{
    public const string OperationTypeName = "SupplierCashDiscountReversal";
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    public ReverseSupplierCashDiscount_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<SupplierCashDiscount_Response>> Handle(ReverseSupplierCashDiscount_Command c, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<SupplierCashDiscount_Response> Fail(string m, string code) => Result<SupplierCashDiscount_Response>.Failure(m, code);

        var key = c.OperationKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 64)
            return Fail("An Idempotency-Key header (up to 64 characters) is required.", SupplierSettlementErrors.Invalid);
        var reason = c.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > 300) return Fail("Give a reason (up to 300 characters).", SupplierSettlementErrors.Invalid);

        var fingerprint = SettlementKeys.Hash($"{c.CashDiscountId:D}|{JsonSerializer.Serialize(reason)}");
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        var claim = await SettlementKeys.ClaimAsync(_db, tenantId, key, OperationTypeName, fingerprint, ct);
        if (claim.Conflict) return Fail("This Idempotency-Key was already used with a different request.", SupplierSettlementErrors.KeyConflict);
        if (!claim.Claimed)
        {
            var replay = JsonSerializer.Deserialize<SupplierCashDiscount_Response>(claim.StoredJson!)
                ?? throw new InvalidOperationException("Stored reversal result could not be read.");
            replay.IsReplay = true;
            return Result<SupplierCashDiscount_Response>.Success(replay);
        }

        // Lock the discount row: two reversals at once wait, and the second sees it already reversed.
        var discount = await _db.SupplierCashDiscounts
            .FromSqlInterpolated($@"SELECT * FROM supplier_cash_discounts WHERE ""TenantId"" = {tenantId} AND ""Id"" = {c.CashDiscountId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);
        if (discount is null) return Fail("Cash discount not found.", SupplierSettlementErrors.NotFound);
        if (discount.Status == SupplierCashDiscountStatus.Reversed)
            return Fail("This cash discount is already reversed.", SupplierSettlementErrors.AlreadyReversed);
        var billNumber = await _db.SupplierBills.AsNoTracking().Where(b => b.Id == discount.SupplierBillId).Select(b => b.BillNumber).FirstAsync(ct);

        var now = DateTime.UtcNow;
        discount.Status = SupplierCashDiscountStatus.Reversed;
        discount.ReversedAt = now;
        discount.ReversedByUserId = _user.UserId;
        discount.ReversalReason = reason;
        discount.UpdatedAt = now;
        _db.SupplierLedgers.Add(new SupplierLedger
        {
            TenantId = tenantId, SupplierId = discount.SupplierId, MovementType = SupplierLedgerMovementType.CashDiscountReversal,
            ReferenceId = discount.Id, AmountDelta = discount.Amount, BalanceAfter = 0m,
            Reason = $"Cash discount on bill {billNumber} reversed: {reason}",
            CreatedByUserId = _user.UserId, OccurredAt = now, CreatedAt = now,
        });
        await _db.SaveChangesAsync(ct);

        var response = new SupplierCashDiscount_Response
        {
            CashDiscountId = discount.Id, SupplierBillId = discount.SupplierBillId, BillNumber = billNumber, DiscountDate = discount.DiscountDate,
            Amount = discount.Amount, WithinTerms = discount.WithinTerms, Status = discount.Status.ToString(),
        };
        await SettlementKeys.StoreAsync(_db, tenantId, key, response, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<SupplierCashDiscount_Response>.Success(response);
    }
}

// ── Settlement view of one bill ────────────────────────────────────────────────────────────────

public class SupplierBillSettlementRow
{
    public DateTime OccurredAt { get; set; }
    public string MovementType { get; set; } = string.Empty;
    public decimal AmountDelta { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class SupplierBillCashDiscountItem
{
    public Guid CashDiscountId { get; set; }
    public DateOnly DiscountDate { get; set; }
    public decimal Amount { get; set; }
    public bool WithinTerms { get; set; }
    public string? Reference { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ReversalReason { get; set; }
}

public class SupplierBillSettlement_Response
{
    public Guid SupplierBillId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public DateOnly BillDate { get; set; }
    public string State { get; set; } = string.Empty;
    public decimal GrandTotal { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal? TermsCashDiscountPercent { get; set; }
    public DateOnly? CashDiscountUntil { get; set; }
    public List<SupplierBillCashDiscountItem> CashDiscounts { get; set; } = new();
    /// <summary>Supplier ledger rows of this bill: the bill, its cash discounts and reversals, and purchase-return credits linked to it.</summary>
    public List<SupplierBillSettlementRow> Ledger { get; set; } = new();
    public decimal NetOwed { get; set; }
}

public class GetSupplierBillSettlement_Query : IRequest<Result<SupplierBillSettlement_Response>>
{
    public Guid SupplierBillId { get; set; }
}

public class GetSupplierBillSettlement_Handler : IRequestHandler<GetSupplierBillSettlement_Query, Result<SupplierBillSettlement_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public GetSupplierBillSettlement_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<SupplierBillSettlement_Response>> Handle(GetSupplierBillSettlement_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var bill = await _db.SupplierBills.AsNoTracking().FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == q.SupplierBillId, ct);
        if (bill is null) return Result<SupplierBillSettlement_Response>.Failure("Supplier bill not found.", SupplierSettlementErrors.NotFound);

        var discounts = await _db.SupplierCashDiscounts.AsNoTracking()
            .Where(d => d.TenantId == tenantId && d.SupplierBillId == bill.Id)
            .OrderBy(d => d.PostedAt).ToListAsync(ct);
        var returnIds = await _db.PurchaseReturns.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.SupplierBillId == bill.Id).Select(r => r.Id).ToListAsync(ct);
        var refs = discounts.Select(d => d.Id).Concat(returnIds).Append(bill.Id).ToList();
        var ledger = await _db.SupplierLedgers.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.SupplierId == bill.SupplierId && refs.Contains(l.ReferenceId))
            .OrderBy(l => l.OccurredAt)
            .Select(l => new { l.OccurredAt, l.MovementType, l.AmountDelta, l.Reason })
            .ToListAsync(ct);
        var rows = ledger.Select(l => new SupplierBillSettlementRow
        {
            OccurredAt = l.OccurredAt, MovementType = l.MovementType.ToString(), AmountDelta = l.AmountDelta, Reason = l.Reason,
        }).ToList();

        return Result<SupplierBillSettlement_Response>.Success(new SupplierBillSettlement_Response
        {
            SupplierBillId = bill.Id, BillNumber = bill.BillNumber, BillDate = bill.BillDate, State = bill.State.ToString(),
            GrandTotal = bill.GrandTotal, DueDate = bill.DueDate, TermsCashDiscountPercent = bill.TermsCashDiscountPercent,
            CashDiscountUntil = bill.CashDiscountUntil,
            CashDiscounts = discounts.Select(d => new SupplierBillCashDiscountItem
            {
                CashDiscountId = d.Id, DiscountDate = d.DiscountDate, Amount = d.Amount, WithinTerms = d.WithinTerms,
                Reference = d.Reference, Status = d.Status.ToString(), ReversalReason = d.ReversalReason,
            }).ToList(),
            Ledger = rows,
            NetOwed = rows.Sum(l => l.AmountDelta),
        });
    }
}
