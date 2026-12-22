using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Domain.Common;
using BoutiquePOS.Domain.Entities.Finance;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.DayBook;

// W4 slice 4 (NR-18; check W4-03): record a shop expense.
//   - Cash: paid out of the recorder's OWN open shift (a cashier may do this, as with a petty paid-out). It is
//     also written as a cash movement (PaidOut, PettyExpense) linked to the expense, so the shift close and the
//     DayBook count the drawer from one source and the expense is not counted twice.
//   - UPI or card: owner or manager only; it does not touch the drawer.
//   - The category is a plain label. It is not an account and nothing is posted to a ledger (DEC-07).
//   - The business date is the day it is recorded (never back-dated). An expense recorded after the day's
//     DayBook was closed shows on that DayBook as a change after close (see DayBookBuilder).

public static class ExpenseErrors
{
    public const string Invalid = "expense_invalid";
    public const string Forbidden = "expense_forbidden";
    public const string ShopNotAllowed = "shop_not_allowed";
}

public class RecordExpense_Command : IRequest<Result<ExpenseItem>>
{
    public Guid? ShopId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; } = PaymentMode.Cash;
    public string? Reference { get; set; }

    // W4 slice 8: from the Idempotency-Key header only.
    [System.Text.Json.Serialization.JsonIgnore] public string? OperationKey { get; set; }
}

public class ExpenseItem
{
    public Guid ExpenseId { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateTime RecordedAt { get; set; }
    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public bool FromDrawer { get; set; }
}

public class RecordExpense_Handler : IRequestHandler<RecordExpense_Command, Result<ExpenseItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public RecordExpense_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<ExpenseItem>> Handle(RecordExpense_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var category = (request.Category ?? string.Empty).Trim();
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        var reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim();

        if (request.Amount <= 0m)
            return Result<ExpenseItem>.Failure("The expense amount must be more than zero.", ExpenseErrors.Invalid);
        if (category.Length < 2 || category.Length > 60)
            return Result<ExpenseItem>.Failure("Give a category of 2 to 60 letters (for example Tea or Courier).", ExpenseErrors.Invalid);
        if (description is { Length: > 200 })
            return Result<ExpenseItem>.Failure("The description can be at most 200 letters.", ExpenseErrors.Invalid);
        if (reference is { Length: > 60 })
            return Result<ExpenseItem>.Failure("The reference can be at most 60 letters.", ExpenseErrors.Invalid);
        if (request.PaymentMode is not (PaymentMode.Cash or PaymentMode.UPI or PaymentMode.Card))
            return Result<ExpenseItem>.Failure("An expense is paid in cash, UPI or card.", ExpenseErrors.Invalid);

        var isCash = request.PaymentMode == PaymentMode.Cash;
        if (!isCash && !RoleNames.IsManagerOrAbove(_user.Role))
            return Result<ExpenseItem>.Failure("Only an owner or manager records a UPI or card expense.", ExpenseErrors.Forbidden);

        await using var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        // W4 slice 8: the same key and request returns the first result; nothing is posted twice.
        var (replay, stored, claimError) = await OperationClaim.ClaimAsync<ExpenseItem>(
            _db, tenantId, request.OperationKey, OperationJournal.Expense, OperationClaim.Fingerprint(request), ct);
        if (claimError is not null) return Result<ExpenseItem>.Failure(claimError, OperationClaim.KeyConflict);
        if (replay) return Result<ExpenseItem>.Success(stored!);

        // Cash comes out of the recorder's own open shift (share-locked, so a shift close waits for this).
        var (shiftId, shiftError) = await ShiftGuard.ResolveForPostingAsync(_db, tenantId, _user.UserId, isCash, ct);
        if (shiftError is not null)
            return Result<ExpenseItem>.Failure(shiftError, ShiftGuard.NoOpenShiftCode);

        var (book, bookError) = await FinanceBooks.ForPostingAsync(_db, tenantId, _user.UserId, _user.Role, shiftId, request.ShopId, ct);
        if (bookError is not null)
            return Result<ExpenseItem>.Failure(bookError, ExpenseErrors.ShopNotAllowed);

        var config = await _db.ShopConfigurations.FirstOrDefaultAsync(c => c.TenantId == tenantId, ct) ?? new ShopConfiguration();
        var now = DateTime.UtcNow;
        var businessDate = BusinessDayResolver.GetBusinessDate(now, config);

        var expense = new Expense
        {
            TenantId = tenantId,
            ShopId = book.ShopId,
            LegalEntityId = book.LegalEntityId,
            ShiftId = shiftId,
            BusinessDate = businessDate,
            OccurredAt = now,
            Category = category,
            Description = description,
            Amount = request.Amount,
            PaymentMode = request.PaymentMode,
            Reference = reference,
            RecordedByUserId = _user.UserId,
            CreatedAt = now,
        };

        if (isCash)
        {
            var movement = new CashMovement
            {
                TenantId = tenantId,
                ShiftId = shiftId!.Value,
                Type = CashMovementType.PaidOut,
                Reason = CashMovementReason.PettyExpense,
                Amount = request.Amount,
                ReasonDetail = $"Expense: {category}",
                BusinessDate = businessDate,
                OccurredAt = now,
                RecordedByUserId = _user.UserId,
                CreatedAt = now,
            };
            _db.CashMovements.Add(movement);
            expense.CashMovementId = movement.Id;
        }
        _db.Expenses.Add(expense);

        _audit.LogInTransaction(AuditAction.ExpenseRecorded, "Expense",
            $"Expense {category} {request.Amount:0.00} paid by {request.PaymentMode} for shop {book.ShopId}.", expense.Id);

        await _db.SaveChangesAsync(ct);
        var by = await _db.Users.AsNoTracking().Where(u => u.Id == _user.UserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        var item = ExpenseMap.ToItem(expense, by ?? string.Empty);
        await OperationClaim.StoreAsync(_db, tenantId, request.OperationKey, item, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Result<ExpenseItem>.Success(item);
    }
}

/// <summary>Expenses of one shop on one business day (owner or manager who can see the shop).</summary>
public class GetExpenses_Query : IRequest<Result<List<ExpenseItem>>>
{
    public Guid ShopId { get; set; }
    public DateOnly BusinessDate { get; set; }
}

public class GetExpenses_Handler : IRequestHandler<GetExpenses_Query, Result<List<ExpenseItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public GetExpenses_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<List<ExpenseItem>>> Handle(GetExpenses_Query request, CancellationToken ct)
    {
        var denied = await DayBookAccess.CheckAsync(_db, _tenant.TenantId, _user, request.ShopId, ct);
        if (denied is not null) return Result<List<ExpenseItem>>.Failure(denied.Value.Message, denied.Value.Code);
        return Result<List<ExpenseItem>>.Success(await ExpenseMap.ListAsync(_db, _tenant.TenantId, request.ShopId, request.BusinessDate, ct));
    }
}

internal static class ExpenseMap
{
    public static ExpenseItem ToItem(Expense e, string by) => new()
    {
        ExpenseId = e.Id, ShopId = e.ShopId, LegalEntityId = e.LegalEntityId, BusinessDate = e.BusinessDate,
        RecordedAt = e.CreatedAt, Category = e.Category, Description = e.Description, Amount = e.Amount,
        PaymentMode = e.PaymentMode.ToString(), Reference = e.Reference, RecordedBy = by, FromDrawer = e.CashMovementId is not null,
    };

    public static async Task<List<ExpenseItem>> ListAsync(IAppDbContext db, Guid tenantId, Guid shopId, DateOnly date, CancellationToken ct)
    {
        var rows = await db.Expenses.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.ShopId == shopId && e.BusinessDate == date)
            .OrderBy(e => e.CreatedAt)
            .ToListAsync(ct);
        var userIds = rows.Select(r => r.RecordedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.Select(r => ToItem(r, names.GetValueOrDefault(r.RecordedByUserId, string.Empty))).ToList();
    }
}
