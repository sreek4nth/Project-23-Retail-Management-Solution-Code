using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Collections.ReverseCollection;

/// <summary>
/// Reverses a previously recorded collection. Consumes a Purpose=CollectionReversal
/// token; writes a compensating CustomerLedger row (never edits the original);
/// marks the CustomerCollection and its CustomerCollectionAllocation rows as
/// ReversedAt. Reversing a reversal is not allowed (ADR 004 Section 5b.2).
/// See C4 ADR 004 D8, D11, 5b.1.
/// </summary>
public class ReverseCollection_Command : IRequest<Result<ReverseCollection_Response>>
{
    public Guid CustomerCollectionId { get; set; }
    public Guid ApprovalTokenId { get; set; }
}

public class ReverseCollection_Response
{
    public Guid CollectionId { get; set; }
    public Guid CustomerId { get; set; }
    public decimal ReversedAmount { get; set; }
    public DateTime ReversedAt { get; set; }
    public decimal CurrentExposure { get; set; }
}

public class ReverseCollection_Validator : AbstractValidator<ReverseCollection_Command>
{
    public ReverseCollection_Validator()
    {
        RuleFor(x => x.CustomerCollectionId).NotEmpty();
        RuleFor(x => x.ApprovalTokenId).NotEmpty();
    }
}

public class ReverseCollection_Handler
    : IRequestHandler<ReverseCollection_Command, Result<ReverseCollection_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public ReverseCollection_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<ReverseCollection_Response>> Handle(
        ReverseCollection_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            // Lock token
            var token = await _db.ApprovalTokens
                .FromSqlRaw("SELECT * FROM approval_tokens WHERE \"Id\" = {0} FOR UPDATE", request.ApprovalTokenId)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(cancellationToken);

            if (token is null)
                return Result<ReverseCollection_Response>.Failure("Approval token not found.");

            if (token.ConsumedAt.HasValue)
                return Result<ReverseCollection_Response>.Failure("Approval token has already been used.");

            if (token.ExpiresAt < DateTime.UtcNow)
                return Result<ReverseCollection_Response>.Failure(
                    "Approval token has expired. Request a fresh manager approval.");

            if (token.Purpose != ApprovalPurpose.CollectionReversal)
                return Result<ReverseCollection_Response>.Failure(
                    $"Approval token has wrong purpose ({token.Purpose}); expected CollectionReversal.");

            if (token.ReferenceEntityId != request.CustomerCollectionId)
                return Result<ReverseCollection_Response>.Failure(
                    "Approval token does not match this collection.");

            // Lock collection
            var collection = await _db.CustomerCollections
                .FromSqlRaw("SELECT * FROM customer_collections WHERE \"Id\" = {0} FOR UPDATE", request.CustomerCollectionId)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(cancellationToken);

            if (collection is null)
                return Result<ReverseCollection_Response>.Failure("Collection not found.");

            if (collection.ReversedAt.HasValue)
                return Result<ReverseCollection_Response>.Failure(
                    "Collection has already been reversed. Reversing a reversal is not allowed.");

            // Verify payload hash
            var expectedHash = ApprovalPayloadHasher.ComputeCollectionReversalHash(
                collection.Id,
                collection.Amount);
            if (!string.Equals(expectedHash, token.ApprovedPayloadHash, StringComparison.OrdinalIgnoreCase))
                return Result<ReverseCollection_Response>.Failure(
                    "Collection has changed since approval. Request a fresh manager approval.");

            // Consume token
            token.ConsumedAt = DateTime.UtcNow;

            // Mark collection + allocations reversed
            var now = DateTime.UtcNow;
            collection.ReversedAt = now;
            collection.ReversedByUserId = _user.UserId;
            collection.ReversalApprovalTokenId = token.Id;
            collection.UpdatedAt = now;

            var allocations = await _db.CustomerCollectionAllocations
                .Where(a => a.TenantId == tenantId
                    && a.CustomerCollectionId == collection.Id
                    && a.ReversedAt == null)
                .ToListAsync(cancellationToken);
            foreach (var alloc in allocations)
                alloc.ReversedAt = now;

            // Compensating ledger row (debit restores what the collection credited).
            _db.CustomerLedgers.Add(new CustomerLedger
            {
                TenantId = tenantId,
                CustomerId = collection.CustomerId,
                AmountDelta = +collection.Amount,
                BalanceAfter = 0m,
                State = CustomerLedgerState.Posted,
                ReferenceType = "CollectionReversal",
                ReferenceId = collection.Id,
                PostedAt = now,
                CreatedByUserId = _user.UserId,
                CreatedAt = now,
            });

            _audit.LogInTransaction(
                AuditAction.CollectionReversed,
                "CustomerCollection",
                $"Reversed collection {collection.Id} of {collection.Amount:F2} for customer {collection.CustomerId}.",
                collection.Id);

            await _db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);

            var exposure = await _db.CustomerLedgers
                .Where(l => l.TenantId == tenantId
                         && l.CustomerId == collection.CustomerId
                         && l.State == CustomerLedgerState.Posted)
                .SumAsync(l => (decimal?)l.AmountDelta, cancellationToken) ?? 0m;

            return Result<ReverseCollection_Response>.Success(new ReverseCollection_Response
            {
                CollectionId = collection.Id,
                CustomerId = collection.CustomerId,
                ReversedAmount = collection.Amount,
                ReversedAt = now,
                CurrentExposure = exposure,
            });
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
}