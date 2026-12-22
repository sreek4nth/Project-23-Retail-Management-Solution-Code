using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierPayments;

// W4 slice 3 (NR-17; W4-02; inherited gap G-19): supplier bills still open, the payments made to a supplier with
// the bills they paid, and reversing a payment once. Synthetic tests only; advances and refunds from suppliers
// need DEC-07b and are not built.

// ── Open bills of a supplier in one shop's books ─────────────────────────────────────────────────────────

public class GetSupplierOpenBills_Query : IRequest<Result<SupplierOpenBills>>
{
    public Guid SupplierId { get; set; }
    public Guid? ShopId { get; set; }
}

public class SupplierOpenBills
{
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
    public decimal TotalOpen { get; set; }
    public List<SupplierOpenBill> Bills { get; set; } = new();
}

public class SupplierOpenBill
{
    public Guid SupplierBillId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public DateTime PostedAt { get; set; }
    public decimal Amount { get; set; }
    public decimal Open { get; set; }
    public int AgeDays { get; set; }
}

public class GetSupplierOpenBills_Handler : IRequestHandler<GetSupplierOpenBills_Query, Result<SupplierOpenBills>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    public GetSupplierOpenBills_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<SupplierOpenBills>> Handle(GetSupplierOpenBills_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await _db.Suppliers.AnyAsync(s => s.Id == q.SupplierId && s.TenantId == tenantId, ct))
            return Result<SupplierOpenBills>.Failure("Supplier not found.", SupplierPaymentErrors.NotFound);
        var (book, error) = await FinanceBooks.ForPostingAsync(_db, tenantId, _user.UserId, _user.Role, null, q.ShopId, ct);
        if (error is not null) return Result<SupplierOpenBills>.Failure(error, "shop_not_allowed");
        var now = DateTime.UtcNow;
        var bills = (await SupplierBillsOpen.ComputeAsync(_db, tenantId, q.SupplierId, book.LegalEntityId, ct)).Where(b => b.Open > 0m)
            .Select(b => new SupplierOpenBill
            {
                SupplierBillId = b.SupplierBillId, BillNumber = b.BillNumber, PostedAt = b.PostedAt, Amount = b.Amount, Open = b.Open,
                AgeDays = Math.Max(0, (int)(now - b.PostedAt).TotalDays),
            }).ToList();
        return Result<SupplierOpenBills>.Success(new SupplierOpenBills
            { ShopId = book.ShopId, LegalEntityId = book.LegalEntityId, TotalOpen = bills.Sum(b => b.Open), Bills = bills });
    }
}

// ── Payments made to a supplier ──────────────────────────────────────────────────────────────────────────

public class GetSupplierPayments_Query : IRequest<Result<List<SupplierPaymentItem>>>
{
    public Guid SupplierId { get; set; }
}

public class SupplierPaymentItem
{
    public Guid SupplierPaymentId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public Guid? LegalEntityId { get; set; }
    public DateTime? ReversedAt { get; set; }
    public string? ReversalReason { get; set; }
    public List<SupplierPaymentBillLine> Bills { get; set; } = new();
}

public class SupplierPaymentBillLine
{
    public string BillNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public bool Reversed { get; set; }
}

public class GetSupplierPayments_Handler : IRequestHandler<GetSupplierPayments_Query, Result<List<SupplierPaymentItem>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    public GetSupplierPayments_Handler(IAppDbContext db, ITenantContext tenant) { _db = db; _tenant = tenant; }

    public async Task<Result<List<SupplierPaymentItem>>> Handle(GetSupplierPayments_Query q, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var payments = await _db.SupplierPayments.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.SupplierId == q.SupplierId)
            .OrderByDescending(p => p.PostedAt).Take(100).ToListAsync(ct);
        var ids = payments.Select(p => p.Id).ToList();
        var allocations = await _db.SupplierPaymentAllocations.AsNoTracking()
            .Where(a => a.TenantId == tenantId && ids.Contains(a.SupplierPaymentId)).ToListAsync(ct);
        var billIds = allocations.Select(a => a.SupplierBillId).Distinct().ToList();
        var numbers = await _db.SupplierBills.AsNoTracking().Where(b => b.TenantId == tenantId && billIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.BillNumber, ct);
        return Result<List<SupplierPaymentItem>>.Success(payments.Select(p => new SupplierPaymentItem
        {
            SupplierPaymentId = p.Id, PaymentDate = p.PaymentDate, Amount = p.Amount, PaymentMode = p.PaymentMode.ToString(),
            Reference = p.Reference, LegalEntityId = p.LegalEntityId, ReversedAt = p.ReversedAt, ReversalReason = p.ReversalReason,
            Bills = allocations.Where(a => a.SupplierPaymentId == p.Id)
                .Select(a => new SupplierPaymentBillLine { BillNumber = numbers.TryGetValue(a.SupplierBillId, out var n) ? n : "(bill)", Amount = a.Amount, Reversed = a.ReversedAt != null })
                .ToList(),
        }).ToList());
    }
}

// ── Reverse a supplier payment once ──────────────────────────────────────────────────────────────────────

public class ReverseSupplierPayment_Command : IRequest<Result<SupplierPaymentItem>>
{
    public Guid SupplierPaymentId { get; set; }
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// An owner or manager reverses a UPI/card/bank payment that was recorded by mistake: the payment row is kept and
/// marked reversed, its bill allocations are reversed, and a "payment reversed" row puts the amount back on the
/// supplier ledger. Two attempts at once give one reversal (row lock). A cash payment is not reversed here: the
/// money left the drawer, so a cash correction is a cash movement (DEC-07e).
/// </summary>
public class ReverseSupplierPayment_Handler : IRequestHandler<ReverseSupplierPayment_Command, Result<SupplierPaymentItem>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    public ReverseSupplierPayment_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user) { _db = db; _tenant = tenant; _user = user; }

    public async Task<Result<SupplierPaymentItem>> Handle(ReverseSupplierPayment_Command c, CancellationToken ct)
    {
        static Result<SupplierPaymentItem> Fail(string m, string code) => Result<SupplierPaymentItem>.Failure(m, code);
        var tenantId = _tenant.TenantId;
        if (!RoleNames.IsManagerOrAbove(_user.Role)) return Fail("Only an owner or manager can reverse a supplier payment.", SupplierPaymentErrors.Forbidden);
        var reason = c.Reason?.Trim() ?? string.Empty;
        if (reason.Length < 3) return Fail("Give the reason for the reversal.", SupplierPaymentErrors.BadAllocation);
        if (reason.Length > 500) reason = reason[..500];

        var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var payment = await _db.SupplierPayments
                .FromSqlInterpolated($@"SELECT * FROM supplier_payments WHERE ""TenantId"" = {tenantId} AND ""Id"" = {c.SupplierPaymentId} FOR UPDATE")
                .IgnoreQueryFilters().FirstOrDefaultAsync(ct);
            string? refusal = payment is null ? "Payment not found."
                : payment.ReversedAt is not null ? "This payment was already reversed."
                : payment.PaymentMode == PaymentMode.Cash ? "A cash payment is not reversed here; record the cash coming back as a cash movement."
                : null;
            if (refusal is not null)
            {
                if (tx is not null) await tx.RollbackAsync(ct);
                return Fail(refusal, payment is null ? SupplierPaymentErrors.NotFound
                    : payment.ReversedAt is not null ? SupplierPaymentErrors.AlreadyReversed : SupplierPaymentErrors.CashNotReversible);
            }

            var now = DateTime.UtcNow;
            payment!.ReversedAt = now;
            payment.ReversedByUserId = _user.UserId;
            payment.ReversalReason = reason;
            var allocations = await _db.SupplierPaymentAllocations
                .Where(a => a.TenantId == tenantId && a.SupplierPaymentId == payment.Id && a.ReversedAt == null).ToListAsync(ct);
            foreach (var a in allocations) a.ReversedAt = now;
            var text = $"Supplier payment of {payment.Amount:0.00} reversed: {reason}";
            var balance = await _db.SupplierLedgers.Where(l => l.TenantId == tenantId && l.SupplierId == payment.SupplierId)
                .SumAsync(l => (decimal?)l.AmountDelta, ct) ?? 0m;
            _db.SupplierLedgers.Add(new SupplierLedger
            {
                TenantId = tenantId, SupplierId = payment.SupplierId, MovementType = SupplierLedgerMovementType.PaymentReversed,
                ReferenceId = payment.Id, ShopId = payment.ShopId, LegalEntityId = payment.LegalEntityId,
                AmountDelta = payment.Amount, BalanceAfter = balance + payment.Amount,
                Reason = text.Length > 500 ? text[..500] : text,
                CreatedByUserId = _user.UserId, OccurredAt = now, CreatedAt = now,
            });
            await _db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);

            var list = await new GetSupplierPayments_Handler(_db, _tenant).Handle(new GetSupplierPayments_Query { SupplierId = payment.SupplierId }, ct);
            return Result<SupplierPaymentItem>.Success(list.Data!.First(p => p.SupplierPaymentId == payment.Id));
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            throw;
        }
    }
}
