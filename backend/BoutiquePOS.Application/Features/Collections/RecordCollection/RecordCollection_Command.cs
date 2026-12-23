using BoutiquePOS.Application.Common.Shifts;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Finance;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Collections.RecordCollection;

/// <summary>
/// Records money received against a customer's receivable. Allocates FIFO across
/// outstanding CustomerLedger debit rows; residual becomes an unapplied credit row.
/// PaymentMode is Cash, UPI, or Card (StoreCredit is not a collection tender).
/// Idempotent via client-supplied IdempotencyKey (unique per tenant).
/// See C4 ADR 004 D7, D10.
/// </summary>
public class RecordCollection_Command : IRequest<Result<RecordCollection_Response>>
{
    public Guid CustomerId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? ReferenceNumber { get; set; }
    public Guid? IdempotencyKey { get; set; }
    public string? Notes { get; set; }
    /// <summary>W4 slice 1: the shop whose books receive the money when there is no open shift (else the shift's shop).</summary>
    public Guid? ShopId { get; set; }
    /// <summary>
    /// W4 slice 2 (NR-16): the dues this money pays, chosen on the screen. Empty = oldest first (C4 rule,
    /// DEC-07c). When given, each amount must be more than zero and at most what is still open on that due,
    /// and together at most the amount received; anything left over is kept unapplied (never spread).
    /// </summary>
    public List<CollectionAllocationInput>? Allocations { get; set; }
}

public class CollectionAllocationInput
{
    public Guid CustomerLedgerId { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>W4 slice 2: reasons a collection is refused (stable codes for the screen and tests).</summary>
public static class CollectionErrors
{
    public const string DuplicateReference = "duplicate_reference";
    public const string BadAllocation = "allocation_invalid";
    public const string OverAllocation = "over_allocation";
}

public class RecordCollection_Response
{
    public Guid CollectionId { get; set; }
    public Guid CustomerId { get; set; }
    public decimal Amount { get; set; }
    public decimal AppliedAmount { get; set; }
    public decimal UnappliedAmount { get; set; }
    public int AllocationsCreated { get; set; }
    public DateTime CollectedAt { get; set; }
    public decimal CurrentExposure { get; set; }
    public Guid? ShopId { get; set; }
    public Guid? LegalEntityId { get; set; }
}

public class RecordCollection_Validator : AbstractValidator<RecordCollection_Command>
{
    public RecordCollection_Validator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Collection amount must be positive.");
        RuleFor(x => x.PaymentMode)
            .Must(m => m == PaymentMode.Cash || m == PaymentMode.UPI || m == PaymentMode.Card)
            .WithMessage("Collection tender must be Cash, UPI, or Card.");
        RuleFor(x => x.ReferenceNumber).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public class RecordCollection_Handler
    : IRequestHandler<RecordCollection_Command, Result<RecordCollection_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public RecordCollection_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<RecordCollection_Response>> Handle(
        RecordCollection_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        if (request.PaymentMode == PaymentMode.StoreCredit)
            return Result<RecordCollection_Response>.Failure(
                "Store credit is not a collection tender.");

        if (request.Amount <= 0m)
            return Result<RecordCollection_Response>.Failure(
                "Collection amount must be positive.");

        // Idempotency check
        if (request.IdempotencyKey.HasValue)
        {
            var existing = await _db.CustomerCollections
                .FirstOrDefaultAsync(c => c.TenantId == tenantId
                    && c.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null)
            {
                return Result<RecordCollection_Response>.Success(new RecordCollection_Response
                {
                    CollectionId = existing.Id,
                    CustomerId = existing.CustomerId,
                    Amount = existing.Amount,
                    AppliedAmount = existing.AppliedAmount,
                    UnappliedAmount = existing.UnappliedAmount,
                    AllocationsCreated = 0,
                    CollectedAt = existing.CollectedAt,
                    CurrentExposure = await CurrentExposure(existing.CustomerId, tenantId, cancellationToken),
                });
            }
        }

        var customerExists = await _db.Customers
            .AnyAsync(c => c.Id == request.CustomerId && c.TenantId == tenantId, cancellationToken);
        if (!customerExists)
            return Result<RecordCollection_Response>.Failure("Customer not found.");

        var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            // C4 P0-6: cash collected must go into the collector's open shift drawer.
            var (shiftId, shiftError) = await ShiftGuard.ResolveForPostingAsync(
                _db, tenantId, _user.UserId,
                isCash: request.PaymentMode == PaymentMode.Cash,
                cancellationToken);
            if (shiftError is not null)
            {
                if (tx is not null) await tx.RollbackAsync(cancellationToken);
                return Result<RecordCollection_Response>.Failure(shiftError, ShiftGuard.NoOpenShiftCode);
            }

            // W4 slice 2 (W4-02): a UPI or card reference can be used for one collection only. The advisory lock
            // makes two requests with the same reference wait for each other, so only the first is accepted.
            var reference = request.ReferenceNumber?.Trim();
            if (request.PaymentMode != PaymentMode.Cash && !string.IsNullOrEmpty(reference))
            {
                var lockKey = $"collection-ref|{tenantId:N}|{(int)request.PaymentMode}|{reference.ToUpperInvariant()}";
                await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", cancellationToken);
                var used = await _db.CustomerCollections.AsNoTracking()
                    .AnyAsync(c => c.TenantId == tenantId && c.PaymentMode == request.PaymentMode && c.ReversedAt == null
                                   && c.ReferenceNumber != null && c.ReferenceNumber.ToUpper() == reference.ToUpper(), cancellationToken);
                if (used)
                {
                    if (tx is not null) await tx.RollbackAsync(cancellationToken);
                    return Result<RecordCollection_Response>.Failure(
                        $"Reference {reference} was already used for another {request.PaymentMode} collection.", CollectionErrors.DuplicateReference);
                }
            }

            // W4 slice 1: the collection belongs to one shop's books (the shift's shop, else the chosen
            // shop, else the main shop) and pays only that legal entity's dues.
            var (book, bookError) = await FinanceBooks.ForPostingAsync(_db, tenantId, _user.UserId, _user.Role, shiftId, request.ShopId, cancellationToken);
            if (bookError is not null)
            {
                if (tx is not null) await tx.RollbackAsync(cancellationToken);
                return Result<RecordCollection_Response>.Failure(bookError, "shop_not_allowed");
            }

            // Load outstanding debit rows (positive AmountDelta, Posted) of this entity in FIFO order
            // under FOR UPDATE so concurrent allocations serialize on the same rows.
            var debits = book.LegalEntityId is Guid entityId
                ? await _db.CustomerLedgers
                    .FromSqlRaw(
                        "SELECT * FROM customer_ledgers WHERE \"TenantId\" = {0} AND \"CustomerId\" = {1} AND \"LegalEntityId\" = {2} AND \"State\" = 0 AND \"AmountDelta\" > 0 AND \"ReferenceType\" <> 'CollectionReversal' ORDER BY \"PostedAt\" ASC, \"Id\" ASC FOR UPDATE",
                        tenantId, request.CustomerId, entityId)
                    .IgnoreQueryFilters()
                    .ToListAsync(cancellationToken)
                : await _db.CustomerLedgers
                    .FromSqlRaw(
                        "SELECT * FROM customer_ledgers WHERE \"TenantId\" = {0} AND \"CustomerId\" = {1} AND \"LegalEntityId\" IS NULL AND \"State\" = 0 AND \"AmountDelta\" > 0 AND \"ReferenceType\" <> 'CollectionReversal' ORDER BY \"PostedAt\" ASC, \"Id\" ASC FOR UPDATE",
                        tenantId, request.CustomerId)
                    .IgnoreQueryFilters()
                    .ToListAsync(cancellationToken);

            // C4 final run, G-01: a reversed opening due is no longer owed, so it is not
            // a debit to allocate against (its compensating row already cancels it).
            var reversedOpeningIds = await _db.CustomerLedgers
                .Where(l => l.TenantId == tenantId && l.CustomerId == request.CustomerId
                         && l.ReferenceType == "OpeningBalanceReversal" && l.ReferenceId != null)
                .Select(l => l.ReferenceId!.Value)
                .ToListAsync(cancellationToken);
            if (reversedOpeningIds.Count > 0)
                debits = debits
                    .Where(d => !(d.ReferenceType == "OpeningBalance" && reversedOpeningIds.Contains(d.Id)))
                    .ToList();

            // Track how much of each debit has already been paid down by prior collections.
            // The remaining per debit = AmountDelta - sum(allocations where CustomerLedgerId = debit.Id and ReversedAt is null).
            var allocationSums = await _db.CustomerCollectionAllocations
                .Where(a => a.TenantId == tenantId
                    && a.ReversedAt == null
                    && debits.Select(d => d.Id).Contains(a.CustomerLedgerId))
                .GroupBy(a => a.CustomerLedgerId)
                .Select(g => new { LedgerId = g.Key, Applied = g.Sum(x => x.AppliedAmount) })
                .ToListAsync(cancellationToken);
            var appliedByLedger = allocationSums.ToDictionary(x => x.LedgerId, x => x.Applied);
            // W5.1-0c (F-47): dues already lowered by returns of goods from a bill are not open either.
            await BoutiquePOS.Application.Features.Returns.Common.CreditReturnRule.AddLoweredToAppliedAsync(
                _db, tenantId, debits.Select(d => (d.Id, d.ReferenceType, d.ReferenceId, d.AmountDelta)), appliedByLedger, cancellationToken);

            var now = DateTime.UtcNow;
            var collection = new CustomerCollection
            {
                TenantId = tenantId,
                ShiftId = shiftId,
                CustomerId = request.CustomerId,
                Amount = request.Amount,
                AppliedAmount = 0m,
                UnappliedAmount = request.Amount,
                PaymentMode = request.PaymentMode,
                ReferenceNumber = request.ReferenceNumber?.Trim(),
                CollectedAt = now,
                CollectedByUserId = _user.UserId,
                IdempotencyKey = request.IdempotencyKey,
                ShopId = book.ShopId,
                LegalEntityId = book.LegalEntityId,
                CreatedAt = now,
            };

            decimal remaining = request.Amount;
            int allocationsCreated = 0;

            // W4 slice 2: the dues chosen on the screen, else oldest first. A chosen due must be an open due of
            // this customer in this entity (a reversal row is never a due, G-20).
            var plan = new List<(CustomerLedger Debit, decimal Amount)>();
            decimal Open(CustomerLedger d) => d.AmountDelta - (appliedByLedger.TryGetValue(d.Id, out var a) ? a : 0m);
            if (request.Allocations is { Count: > 0 } chosen)
            {
                string? problem = null;
                var code = CollectionErrors.BadAllocation;
                if (chosen.Select(x => x.CustomerLedgerId).Distinct().Count() != chosen.Count) problem = "The same due is chosen twice.";
                foreach (var pick in chosen)
                {
                    if (problem is not null) break;
                    var debit = debits.FirstOrDefault(d => d.Id == pick.CustomerLedgerId);
                    if (pick.Amount <= 0m) problem = "Each amount paid against a due must be more than zero.";
                    else if (debit is null) problem = "A chosen due is not an open due of this customer in these books.";
                    else if (pick.Amount > Open(debit)) { problem = $"{pick.Amount:0.00} is more than the {Open(debit):0.00} still open on that due."; code = CollectionErrors.OverAllocation; }
                    else plan.Add((debit, pick.Amount));
                }
                if (problem is null && chosen.Sum(x => x.Amount) > request.Amount)
                {
                    problem = $"The amounts paid against dues ({chosen.Sum(x => x.Amount):0.00}) are more than the money received ({request.Amount:0.00}).";
                    code = CollectionErrors.OverAllocation;
                }
                if (problem is not null)
                {
                    if (tx is not null) await tx.RollbackAsync(cancellationToken);
                    return Result<RecordCollection_Response>.Failure(problem, code);
                }
            }
            else
            {
                var left = request.Amount;
                foreach (var debit in debits)
                {
                    if (left <= 0m) break;
                    var open = Open(debit);
                    if (open <= 0m) continue;
                    var take = Math.Min(left, open);
                    plan.Add((debit, take));
                    left -= take;
                }
            }

            _db.CustomerCollections.Add(collection);   // only once the plan is valid
            foreach (var (debit, apply) in plan)
            {
                _db.CustomerCollectionAllocations.Add(new CustomerCollectionAllocation
                {
                    TenantId = tenantId,
                    CustomerCollectionId = collection.Id,
                    CustomerLedgerId = debit.Id,
                    AppliedAmount = apply,
                    CreatedAt = now,
                });

                remaining -= apply;
                allocationsCreated++;
            }

            collection.AppliedAmount = request.Amount - remaining;
            collection.UnappliedAmount = remaining;

            // Ledger credit row for the collection itself (money received).
            // ReferenceType = Collection links to the collection; allocation rows handle per-debit mapping.
            _db.CustomerLedgers.Add(new CustomerLedger
            {
                TenantId = tenantId,
                CustomerId = request.CustomerId,
                AmountDelta = -request.Amount,
                BalanceAfter = 0m,
                State = CustomerLedgerState.Posted,
                ReferenceType = "Collection",
                ReferenceId = collection.Id,
                ShopId = book.ShopId,
                LegalEntityId = book.LegalEntityId,
                PostedAt = now,
                CreatedByUserId = _user.UserId,
                Notes = request.Notes?.Trim(),
                CreatedAt = now,
            });

            _audit.LogInTransaction(
                AuditAction.CollectionRecorded,
                "CustomerCollection",
                $"Collection of {request.Amount:F2} ({request.PaymentMode}) from customer {request.CustomerId}. Applied {collection.AppliedAmount:F2}, unapplied {collection.UnappliedAmount:F2}.",
                collection.Id);

            await _db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);

            var exposure = await CurrentExposure(request.CustomerId, tenantId, cancellationToken);

            return Result<RecordCollection_Response>.Success(new RecordCollection_Response
            {
                CollectionId = collection.Id,
                CustomerId = collection.CustomerId,
                Amount = collection.Amount,
                AppliedAmount = collection.AppliedAmount,
                UnappliedAmount = collection.UnappliedAmount,
                AllocationsCreated = allocationsCreated,
                CollectedAt = collection.CollectedAt,
                CurrentExposure = exposure,
                ShopId = collection.ShopId,
                LegalEntityId = collection.LegalEntityId,
            });
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task<decimal> CurrentExposure(Guid customerId, Guid tenantId, CancellationToken ct)
    {
        return await _db.CustomerLedgers
            .Where(l => l.TenantId == tenantId
                     && l.CustomerId == customerId
                     && l.State == CustomerLedgerState.Posted)
            .SumAsync(l => (decimal?)l.AmountDelta, ct) ?? 0m;
    }
}