using System.Globalization;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.CustomerOpeningBalance;

// C4 final run (09 Dec 2026) — G-01, maintainer decision "APPROVED FOR
// IMPLEMENTATION": a minimal, permission-controlled workflow to record an
// approved customer opening receivable (Owner/Manager only at the API, G-05).
//
// Model (no schema change; reuses the ADR-004 append-only customer ledger):
//   * Posting writes ONE customer_ledgers row: ReferenceType "OpeningBalance"
//     (the same type the Golden Day fixture seeds), State Posted, AmountDelta
//     +amount, PostedAt = the balance-as-of date, Notes = reference + reason,
//     CreatedByUserId = the poster. No sale, tax, payment, shift or cash row.
//   * At most one ACTIVE opening due per customer (active = not reversed). The
//     customer row is locked FOR UPDATE so two concurrent posts cannot both pass.
//   * Reversal (the correction path: reverse, then post the right amount) needs a
//     manager/owner PIN, a reason, and no collections still applied to the
//     opening due. It writes a compensating row ("OpeningBalanceReversal",
//     -amount, ReferenceId = original row) — the original row is never edited —
//     plus a consumed Purpose=Reversal approval token and an audit entry.
//   * Reports: the customer-balances report does not age opening dues (their
//     invoice history is unknown); they appear as UnagedBalance.

public static class OpeningBalanceRefs
{
    public const string Opening = "OpeningBalance";
    public const string Reversal = "OpeningBalanceReversal";
}

// ── Query: opening dues of one customer ──────────────────────────────────────

public class GetCustomerOpeningBalances_Query : IRequest<Result<List<CustomerOpeningBalanceEntry>>>
{
    public Guid CustomerId { get; set; }
}

public class CustomerOpeningBalanceEntry
{
    public Guid LedgerId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly AsOfDate { get; set; }
    public string? Notes { get; set; }
    public DateTime RecordedAt { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public bool IsReversed { get; set; }
    public DateTime? ReversedAt { get; set; }
    public string? ReversedBy { get; set; }
    public string? ReversalReason { get; set; }
    public decimal AppliedByCollections { get; set; }
}

public class GetCustomerOpeningBalances_Handler
    : IRequestHandler<GetCustomerOpeningBalances_Query, Result<List<CustomerOpeningBalanceEntry>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public GetCustomerOpeningBalances_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<List<CustomerOpeningBalanceEntry>>> Handle(
        GetCustomerOpeningBalances_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await _db.Customers.AnyAsync(c => c.Id == request.CustomerId && c.TenantId == tenantId, ct))
            return Result<List<CustomerOpeningBalanceEntry>>.Failure("Customer not found.");

        var rows = await _db.CustomerLedgers.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.CustomerId == request.CustomerId
                     && (l.ReferenceType == OpeningBalanceRefs.Opening || l.ReferenceType == OpeningBalanceRefs.Reversal))
            .ToListAsync(ct);
        var openingIds = rows.Where(r => r.ReferenceType == OpeningBalanceRefs.Opening).Select(r => r.Id).ToList();
        var applied = await _db.CustomerCollectionAllocations.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.ReversedAt == null && openingIds.Contains(a.CustomerLedgerId))
            .GroupBy(a => a.CustomerLedgerId)
            .Select(g => new { Id = g.Key, Sum = g.Sum(x => x.AppliedAmount) })
            .ToListAsync(ct);
        var userIds = rows.Select(r => r.CreatedByUserId).Distinct().ToList();
        var names = await _db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToListAsync(ct);
        string Name(Guid id) => names.FirstOrDefault(n => n.Id == id)?.FullName ?? string.Empty;

        var result = rows.Where(r => r.ReferenceType == OpeningBalanceRefs.Opening)
            .OrderByDescending(r => r.CreatedAt)
            .Select(o =>
            {
                var rev = rows.FirstOrDefault(r => r.ReferenceType == OpeningBalanceRefs.Reversal && r.ReferenceId == o.Id);
                return new CustomerOpeningBalanceEntry
                {
                    LedgerId = o.Id,
                    Amount = o.AmountDelta,
                    AsOfDate = DateOnly.FromDateTime(o.PostedAt),
                    Notes = o.Notes,
                    RecordedAt = o.CreatedAt,
                    RecordedBy = Name(o.CreatedByUserId),
                    IsReversed = rev is not null,
                    ReversedAt = rev?.CreatedAt,
                    ReversedBy = rev is null ? null : Name(rev.CreatedByUserId),
                    ReversalReason = rev?.Notes,
                    AppliedByCollections = applied.FirstOrDefault(a => a.Id == o.Id)?.Sum ?? 0m,
                };
            })
            .ToList();
        return Result<List<CustomerOpeningBalanceEntry>>.Success(result);
    }
}

// ── Command: post an opening due ─────────────────────────────────────────────

public class PostCustomerOpeningBalance_Command : IRequest<Result<CustomerOpeningBalanceEntry>>
{
    public Guid CustomerId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly AsOfDate { get; set; }
    public string? Reference { get; set; }
    public string Reason { get; set; } = string.Empty;
    /// <summary>W4 slice 1: the shop (and so the legal entity) the old due is owed to; the main shop when empty.</summary>
    public Guid? ShopId { get; set; }
}

public class PostCustomerOpeningBalance_Validator : AbstractValidator<PostCustomerOpeningBalance_Command>
{
    public PostCustomerOpeningBalance_Validator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Opening due must be greater than zero.")
            .Must(a => decimal.Round(a, 2) == a).WithMessage("Opening due cannot have more than 2 decimal places.")
            .LessThanOrEqualTo(10000000m).WithMessage("Opening due exceeds the permitted maximum.");
        RuleFor(x => x.AsOfDate).NotEmpty().WithMessage("Balance-as-of date is required.");
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Reason is required.").MaximumLength(200);
        RuleFor(x => x.Reference).MaximumLength(100);
    }
}

public class PostCustomerOpeningBalance_Handler
    : IRequestHandler<PostCustomerOpeningBalance_Command, Result<CustomerOpeningBalanceEntry>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public PostCustomerOpeningBalance_Handler(IAppDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IAuditLogService audit)
    { _db = db; _tenant = tenant; _user = user; _audit = audit; }

    public async Task<Result<CustomerOpeningBalanceEntry>> Handle(
        PostCustomerOpeningBalance_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        // Defence in depth: the API policy already restricts this to Owner/Manager.
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<CustomerOpeningBalanceEntry>.Failure("Only an owner or manager can record an opening due.", "forbidden");
        if (request.Amount <= 0m)
            return Result<CustomerOpeningBalanceEntry>.Failure("Opening due must be greater than zero.");
        if (request.AsOfDate > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)))
            return Result<CustomerOpeningBalanceEntry>.Failure("Balance-as-of date cannot be in the future.");
        if (string.IsNullOrWhiteSpace(request.Reason))
            return Result<CustomerOpeningBalanceEntry>.Failure("Reason is required.");

        var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            // Serialize per customer so two concurrent posts cannot both pass the duplicate check.
            var customer = await _db.Customers
                .FromSqlRaw("SELECT * FROM customers WHERE \"Id\" = {0} AND \"TenantId\" = {1} FOR UPDATE", request.CustomerId, tenantId)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);
            if (customer is null)
            {
                if (tx is not null) await tx.RollbackAsync(ct);
                return Result<CustomerOpeningBalanceEntry>.Failure("Customer not found.");
            }

            var (book, bookError) = await FinanceBooks.ForPostingAsync(_db, tenantId, _user.UserId, _user.Role, null, request.ShopId, ct);
            if (bookError is not null)
            {
                if (tx is not null) await tx.RollbackAsync(ct);
                return Result<CustomerOpeningBalanceEntry>.Failure(bookError, "shop_not_allowed");
            }

            var active = await ActiveOpeningAsync(_db, tenantId, request.CustomerId, ct, book.LegalEntityId);
            if (active is not null)
            {
                if (tx is not null) await tx.RollbackAsync(ct);
                return Result<CustomerOpeningBalanceEntry>.Failure(
                    $"This customer already has an opening due of {active.AmountDelta:0.00} as of {active.PostedAt:yyyy-MM-dd}. Reverse it first to correct it.",
                    "opening_balance_exists");
            }

            var now = DateTime.UtcNow;
            var notes = $"Opening due as of {request.AsOfDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
                      + (string.IsNullOrWhiteSpace(request.Reference) ? "" : $" | Ref: {request.Reference.Trim()}")
                      + $" | Reason: {request.Reason.Trim()}";
            var row = new CustomerLedger
            {
                TenantId = tenantId,
                CustomerId = request.CustomerId,
                AmountDelta = request.Amount,
                BalanceAfter = 0m, // balances derive from SUM(AmountDelta) (ADR-004)
                State = CustomerLedgerState.Posted,
                ReferenceType = OpeningBalanceRefs.Opening,
                ShopId = book.ShopId,
                LegalEntityId = book.LegalEntityId,
                PostedAt = DateTime.SpecifyKind(request.AsOfDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc),
                CreatedByUserId = _user.UserId,
                Notes = notes.Length > 500 ? notes[..500] : notes,
                CreatedAt = now,
            };
            _db.CustomerLedgers.Add(row);

            _audit.LogInTransaction(AuditAction.CustomerOpeningBalancePosted, "CustomerLedger",
                $"Opening due {request.Amount:0.00} recorded for customer {request.CustomerId}. {notes}", row.Id);

            await _db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);

            return Result<CustomerOpeningBalanceEntry>.Success(new CustomerOpeningBalanceEntry
            {
                LedgerId = row.Id, Amount = row.AmountDelta, AsOfDate = request.AsOfDate, Notes = row.Notes,
                RecordedAt = now, IsReversed = false,
            });
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            throw;
        }
    }

    /// <summary>
    /// The customer's active (not reversed) opening due. W4 slice 2: one per legal entity, because each
    /// shop's books are separate; with no entity given (or a group without shops), any entity counts.
    /// </summary>
    internal static async Task<CustomerLedger?> ActiveOpeningAsync(IAppDbContext db, Guid tenantId, Guid customerId, CancellationToken ct, Guid? legalEntityId = null)
    {
        var openings = await db.CustomerLedgers
            .Where(l => l.TenantId == tenantId && l.CustomerId == customerId && l.ReferenceType == OpeningBalanceRefs.Opening
                     && (legalEntityId == null || l.LegalEntityId == legalEntityId))
            .ToListAsync(ct);
        if (openings.Count == 0) return null;
        var ids = openings.Select(o => o.Id).ToList();
        var reversed = await db.CustomerLedgers
            .Where(l => l.TenantId == tenantId && l.ReferenceType == OpeningBalanceRefs.Reversal
                     && l.ReferenceId != null && ids.Contains(l.ReferenceId.Value))
            .Select(l => l.ReferenceId!.Value)
            .ToListAsync(ct);
        return openings.FirstOrDefault(o => !reversed.Contains(o.Id));
    }
}

// ── Command: reverse an opening due (manager PIN + reason) ───────────────────

public class ReverseCustomerOpeningBalance_Command : IRequest<Result<CustomerOpeningBalanceEntry>>
{
    public Guid CustomerId { get; set; }
    public Guid LedgerId { get; set; }
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public class ReverseCustomerOpeningBalance_Validator : AbstractValidator<ReverseCustomerOpeningBalance_Command>
{
    public ReverseCustomerOpeningBalance_Validator()
    {
        RuleFor(x => x.LedgerId).NotEmpty();
        RuleFor(x => x.ManagerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.Pin).NotEmpty().Matches(@"^\d{4,6}$").WithMessage("PIN must be 4 to 6 digits.");
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Reason is required.").MaximumLength(200);
    }
}

public class ReverseCustomerOpeningBalance_Handler
    : IRequestHandler<ReverseCustomerOpeningBalance_Command, Result<CustomerOpeningBalanceEntry>>
{
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher _hasher;
    private readonly IAuditLogService _audit;

    public ReverseCustomerOpeningBalance_Handler(IAppDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IPasswordHasher hasher, IAuditLogService audit)
    { _db = db; _tenant = tenant; _user = user; _hasher = hasher; _audit = audit; }

    public async Task<Result<CustomerOpeningBalanceEntry>> Handle(
        ReverseCustomerOpeningBalance_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<CustomerOpeningBalanceEntry>.Failure("Only an owner or manager can reverse an opening due.", "forbidden");
        if (string.IsNullOrWhiteSpace(request.Reason))
            return Result<CustomerOpeningBalanceEntry>.Failure("Reason is required.");

        // Manager PIN check — same rules as the other approval flows (C4 NEW-5:
        // the approver must belong to this shop; lockout after 5 failures).
        var manager = await _db.Users.FirstOrDefaultAsync(
            u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == tenantId, ct);
        if (manager is null)
            return Result<CustomerOpeningBalanceEntry>.Failure("Manager not found.");
        if (manager.Role != UserRole.StoreManager && manager.Role != UserRole.BoutiqueOwner && manager.Role != UserRole.SuperAdmin)
            return Result<CustomerOpeningBalanceEntry>.Failure("This user cannot approve. Only managers and owners can.");
        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
            return Result<CustomerOpeningBalanceEntry>.Failure(
                $"Manager account is locked. Try again in {(int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes)} minute(s).");
        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<CustomerOpeningBalanceEntry>.Failure("Manager has not set a PIN.");
        if (!_hasher.Verify(request.Pin, manager.PinHash))
        {
            manager.FailedLoginCount += 1;
            if (manager.FailedLoginCount >= MaxFailedAttempts)
            {
                manager.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                manager.FailedLoginCount = 0;
            }
            await _db.SaveChangesAsync(ct);
            return Result<CustomerOpeningBalanceEntry>.Failure("Invalid PIN.");
        }
        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            // Lock the opening row; collections also lock debit rows FOR UPDATE, so a
            // concurrent collection and this reversal serialize.
            var opening = await _db.CustomerLedgers
                .FromSqlRaw("SELECT * FROM customer_ledgers WHERE \"Id\" = {0} AND \"TenantId\" = {1} FOR UPDATE", request.LedgerId, tenantId)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);
            if (opening is null || opening.ReferenceType != OpeningBalanceRefs.Opening
                || (request.CustomerId != Guid.Empty && opening.CustomerId != request.CustomerId))
            {
                if (tx is not null) await tx.RollbackAsync(ct);
                return Result<CustomerOpeningBalanceEntry>.Failure("Opening due not found.");
            }

            var alreadyReversed = await _db.CustomerLedgers.AnyAsync(l => l.TenantId == tenantId
                && l.ReferenceType == OpeningBalanceRefs.Reversal && l.ReferenceId == opening.Id, ct);
            if (alreadyReversed)
            {
                if (tx is not null) await tx.RollbackAsync(ct);
                return Result<CustomerOpeningBalanceEntry>.Failure("This opening due has already been reversed.");
            }

            var applied = await _db.CustomerCollectionAllocations
                .Where(a => a.TenantId == tenantId && a.ReversedAt == null && a.CustomerLedgerId == opening.Id)
                .SumAsync(a => (decimal?)a.AppliedAmount, ct) ?? 0m;
            if (applied > 0m)
            {
                if (tx is not null) await tx.RollbackAsync(ct);
                return Result<CustomerOpeningBalanceEntry>.Failure(
                    $"{applied:0.00} has already been collected against this opening due. Reverse those collections first.",
                    "opening_balance_has_collections");
            }

            var now = DateTime.UtcNow;
            var token = new ApprovalToken
            {
                TenantId = tenantId,
                CashierUserId = _user.UserId,
                ManagerUserId = manager.Id,
                Purpose = ApprovalPurpose.Reversal,
                ReferenceEntityType = "CustomerLedger",
                ReferenceEntityId = opening.Id,
                IssuedAt = now,
                ExpiresAt = now.AddSeconds(60),
                ConsumedAt = now,
                ApprovedPayloadHash = ApprovalPayloadHasher.ComputeOpeningBalanceReversalHash(opening.Id, opening.AmountDelta),
            };
            _db.ApprovalTokens.Add(token);

            var reason = request.Reason.Trim();
            _db.CustomerLedgers.Add(new CustomerLedger
            {
                TenantId = tenantId,
                CustomerId = opening.CustomerId,
                AmountDelta = -opening.AmountDelta,
                BalanceAfter = 0m,
                State = CustomerLedgerState.Posted,
                ReferenceType = OpeningBalanceRefs.Reversal,
                ReferenceId = opening.Id,
                PostedAt = now,
                CreatedByUserId = _user.UserId,
                Notes = $"Reversal approved by {manager.FullName}: {reason}".Length > 500
                    ? $"Reversal approved by {manager.FullName}: {reason}"[..500]
                    : $"Reversal approved by {manager.FullName}: {reason}",
                CreatedAt = now,
            });

            _audit.LogInTransaction(AuditAction.CustomerOpeningBalanceReversed, "CustomerLedger",
                $"Opening due {opening.AmountDelta:0.00} for customer {opening.CustomerId} reversed; approved by {manager.FullName}. Reason: {reason}",
                opening.Id);

            await _db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);

            return Result<CustomerOpeningBalanceEntry>.Success(new CustomerOpeningBalanceEntry
            {
                LedgerId = opening.Id, Amount = opening.AmountDelta, AsOfDate = DateOnly.FromDateTime(opening.PostedAt),
                Notes = opening.Notes, RecordedAt = opening.CreatedAt, IsReversed = true, ReversedAt = now,
                ReversedBy = manager.FullName, ReversalReason = reason,
            });
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            throw;
        }
    }
}
