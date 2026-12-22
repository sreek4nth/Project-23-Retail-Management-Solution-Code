using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BoutiquePOS.Application.Features.SupplierPayments;

public class RecordSupplierPayment_Handler
    : IRequestHandler<RecordSupplierPayment_Command, Result<RecordSupplierPayment_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public RecordSupplierPayment_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<RecordSupplierPayment_Response>> Handle(
        RecordSupplierPayment_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        if (request.Amount <= 0m)
            return Result<RecordSupplierPayment_Response>.Failure("Payment amount must be greater than zero.");

        var supplier = await _db.Suppliers
            .FirstOrDefaultAsync(s => s.Id == request.SupplierId && s.TenantId == tenantId, cancellationToken);
        if (supplier is null)
            return Result<RecordSupplierPayment_Response>.Failure("Supplier not found.");

        var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            // C4 final run (G-11): idempotency claim, mirroring ProcessExchange_Handler /
            // CompleteSale_Handler. Only engaged when the caller sends Idempotency-Key.
            // The claim row is inside this transaction, so any failure below rolls it
            // back and the same key can be retried.
            var operationKey = string.IsNullOrWhiteSpace(request.OperationKey) ? null : request.OperationKey.Trim();
            if (operationKey is not null)
            {
                var fingerprint = ComputeFingerprint(request);
                var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                    INSERT INTO posted_operations (""Id"", ""CreatedAt"", ""TenantId"", ""OperationKey"", ""OperationType"", ""RequestFingerprint"", ""ResponseJson"")
                    VALUES ({Guid.NewGuid()}, {DateTime.UtcNow}, {tenantId}, {operationKey}, {OperationTypeName}, {fingerprint}, {string.Empty})
                    ON CONFLICT (""TenantId"", ""OperationKey"") DO NOTHING", cancellationToken);

                if (claimed == 0)
                {
                    var existing = await _db.PostedOperations
                        .AsNoTracking()
                        .Where(o => o.TenantId == tenantId && o.OperationKey == operationKey)
                        .Select(o => new { o.OperationType, o.RequestFingerprint, o.ResponseJson })
                        .FirstAsync(cancellationToken);

                    if (tx is not null) await tx.RollbackAsync(cancellationToken);

                    if (existing.OperationType != OperationTypeName || existing.RequestFingerprint != fingerprint)
                        return Result<RecordSupplierPayment_Response>.Failure(
                            "This Idempotency-Key was already used with a different request.", "operation_key_conflict");

                    if (string.IsNullOrEmpty(existing.ResponseJson))
                        throw new InvalidOperationException("Stored response for this operation key is empty.");

                    var replay = JsonSerializer.Deserialize<RecordSupplierPayment_Response>(existing.ResponseJson)
                        ?? throw new InvalidOperationException("Stored response for this operation key could not be read.");
                    replay.IsReplay = true;
                    return Result<RecordSupplierPayment_Response>.Success(replay);
                }
            }

            // C4 P0-6: a cash supplier payment is paid out of the poster's open shift.
            var (shiftId, shiftError) = await ShiftGuard.ResolveForPostingAsync(
                _db, tenantId, _user.UserId,
                isCash: request.PaymentMode == PaymentMode.Cash,
                cancellationToken);
            if (shiftError is not null)
            {
                if (tx is not null) await tx.RollbackAsync(cancellationToken);
                return Result<RecordSupplierPayment_Response>.Failure(shiftError, ShiftGuard.NoOpenShiftCode);
            }

            // W4 slice 1: the payment belongs to one shop's books (shift's shop, else chosen shop, else main shop).
            var (book, bookError) = await FinanceBooks.ForPostingAsync(_db, tenantId, _user.UserId, _user.Role, shiftId, request.ShopId, cancellationToken);
            if (bookError is not null)
            {
                if (tx is not null) await tx.RollbackAsync(cancellationToken);
                return Result<RecordSupplierPayment_Response>.Failure(bookError, "shop_not_allowed");
            }

            // W4 slice 3 (G-19): payments to one supplier are made one at a time; a payment may not be more than
            // is still open on that supplier's bills in these books, and it is put against bills.
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $@"SELECT 1 FROM ""Suppliers"" WHERE ""Id"" = {request.SupplierId} AND ""TenantId"" = {tenantId} FOR UPDATE", cancellationToken);
            var openBills = (await SupplierBillsOpen.ComputeAsync(_db, tenantId, request.SupplierId, book.LegalEntityId, cancellationToken))
                .Where(b => b.Open > 0m).ToList();
            var owed = openBills.Sum(b => b.Open);
            string? refusal = null;
            var refusalCode = SupplierPaymentErrors.BadAllocation;
            if (request.Amount > owed)
            {
                refusal = owed <= 0m
                    ? "Nothing is owed to this supplier in these books. A payment in advance needs a decision (DEC-07b)."
                    : $"{request.Amount:0.00} is more than the {owed:0.00} owed to this supplier in these books. A payment in advance needs a decision (DEC-07b).";
                refusalCode = SupplierPaymentErrors.Overpayment;
            }
            var plan = new List<(Guid BillId, decimal Amount)>();
            var chosen = request.Allocations ?? new List<SupplierAllocationInput>();
            if (refusal is null && chosen.Count > 0)
            {
                if (chosen.Select(x => x.SupplierBillId).Distinct().Count() != chosen.Count) refusal = "The same bill is chosen twice.";
                foreach (var pick in chosen)
                {
                    if (refusal is not null) break;
                    var bill = openBills.FirstOrDefault(b => b.SupplierBillId == pick.SupplierBillId);
                    if (pick.Amount <= 0m) refusal = "Each amount paid against a bill must be more than zero.";
                    else if (bill is null) refusal = "A chosen bill is not an open bill of this supplier in these books.";
                    else if (pick.Amount > bill.Open) { refusal = $"{pick.Amount:0.00} is more than the {bill.Open:0.00} still open on bill {bill.BillNumber}."; refusalCode = SupplierPaymentErrors.OverAllocation; }
                    else plan.Add((bill.SupplierBillId, pick.Amount));
                }
                if (refusal is null && chosen.Sum(x => x.Amount) > request.Amount)
                {
                    refusal = $"The amounts on bills ({chosen.Sum(x => x.Amount):0.00}) are more than the payment ({request.Amount:0.00}).";
                    refusalCode = SupplierPaymentErrors.OverAllocation;
                }
            }
            if (refusal is not null)
            {
                if (tx is not null) await tx.RollbackAsync(cancellationToken);
                return Result<RecordSupplierPayment_Response>.Failure(refusal, refusalCode);
            }
            var left = request.Amount - plan.Sum(p => p.Amount);
            foreach (var bill in openBills)
            {
                if (left <= 0m) break;
                var room = bill.Open - plan.Where(p => p.BillId == bill.SupplierBillId).Sum(p => p.Amount);
                if (room <= 0m) continue;
                var take = Math.Min(left, room);
                plan.Add((bill.SupplierBillId, take));
                left -= take;
            }

            var payment = new SupplierPayment
            {
                TenantId = tenantId,
                ShiftId = shiftId,
                ShopId = book.ShopId,
                LegalEntityId = book.LegalEntityId,
                SupplierId = request.SupplierId,
                PaymentDate = request.PaymentDate,
                Amount = request.Amount,
                PaymentMode = request.PaymentMode,
                Reference = request.Reference?.Trim(),
                Remarks = request.Remarks?.Trim(),
                PostedAt = DateTime.UtcNow,
                PostedByUserId = _user.UserId,
                CreatedAt = DateTime.UtcNow,
            };
            _db.SupplierPayments.Add(payment);
            foreach (var (billId, amount) in plan.GroupBy(x => x.BillId).Select(g => (g.Key, g.Sum(x => x.Amount))))
                _db.SupplierPaymentAllocations.Add(new SupplierPaymentAllocation
                    { TenantId = tenantId, SupplierPaymentId = payment.Id, SupplierBillId = billId, Amount = amount, CreatedAt = DateTime.UtcNow });

            // Balance = existing sum + this payment (negative delta reduces payable).
            var existingBalance = await _db.SupplierLedgers
                .Where(l => l.TenantId == tenantId && l.SupplierId == request.SupplierId)
                .SumAsync(l => (decimal?)l.AmountDelta, cancellationToken) ?? 0m;
            var newBalance = existingBalance - request.Amount;

            _db.SupplierLedgers.Add(new SupplierLedger
            {
                TenantId = tenantId,
                SupplierId = request.SupplierId,
                MovementType = SupplierLedgerMovementType.PaymentPosted,
                ReferenceId = payment.Id,
                ShopId = book.ShopId,
                LegalEntityId = book.LegalEntityId,
                AmountDelta = -request.Amount,
                BalanceAfter = newBalance,
                Reason = $"Supplier payment of {request.Amount:0.00}",
                CreatedByUserId = _user.UserId,
                OccurredAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
            });

            var response = new RecordSupplierPayment_Response
            {
                SupplierPaymentId = payment.Id,
                Amount = payment.Amount,
                SupplierBalanceAfter = newBalance,
                Allocations = plan.GroupBy(x => x.BillId).Select(g => new SupplierAllocationInput { SupplierBillId = g.Key, Amount = g.Sum(x => x.Amount) }).ToList(),
            };

            // Store the replayable response in the claimed row before the commit, so a
            // committed payment always has a response for any retry to replay.
            if (operationKey is not null)
            {
                var stored = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                    UPDATE posted_operations
                    SET ""ResponseJson"" = {JsonSerializer.Serialize(response)}, ""UpdatedAt"" = {DateTime.UtcNow}
                    WHERE ""TenantId"" = {tenantId} AND ""OperationKey"" = {operationKey}", cancellationToken);
                if (stored != 1)
                    throw new InvalidOperationException("Operation key row was not found when storing the response.");
            }

            await _db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);

            return Result<RecordSupplierPayment_Response>.Success(response);
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private const string OperationTypeName = "RecordSupplierPayment";

    private static string ComputeFingerprint(RecordSupplierPayment_Command r)
    {
        static string Q(string? s) => s is null ? "null" : JsonSerializer.Serialize(s);
        var sb = new StringBuilder();
        sb.Append("sup=").Append(r.SupplierId.ToString("D")).Append('|');
        sb.Append("date=").Append(r.PaymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|');
        sb.Append("amt=").Append(r.Amount.ToString("0.############################", CultureInfo.InvariantCulture)).Append('|');
        sb.Append("mode=").Append((int)r.PaymentMode).Append('|');
        sb.Append("ref=").Append(Q(r.Reference?.Trim())).Append('|');
        sb.Append("rem=").Append(Q(r.Remarks?.Trim())).Append('|');
        if (r.ShopId is Guid shop) sb.Append("shop=").Append(shop.ToString("D")).Append('|');   // W4 slice 1 (absent = as before)
        if (r.Allocations is { Count: > 0 } picks)   // W4 slice 3
            foreach (var a in picks.OrderBy(a => a.SupplierBillId))
                sb.Append("bill=").Append(a.SupplierBillId.ToString("D")).Append(':').Append(a.Amount.ToString("0.############", CultureInfo.InvariantCulture)).Append('|');
        // Column is varchar(64): store the SHA-256 hex, as ProcessExchange_Handler does.
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
