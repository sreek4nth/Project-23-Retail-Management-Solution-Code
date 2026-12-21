using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierBills;

/// <summary>
/// Consumes a Purpose=BillDiscrepancy approval token and closes out a
/// disputed supplier bill. When every line reaches a postable state
/// (Matched or DiscrepancyApproved), the bill transitions Disputed -> Posted
/// and a SupplierLedger BillPosted row is written.
///
/// State guarantees (ADR 003 sections 6, 7, 12, 16):
///   - Token must be unconsumed and unexpired.
///   - Token purpose must be BillDiscrepancy.
///   - Recomputed payload hash must match; a changed line invalidates the token.
///   - Token ReferenceEntityId must equal the line being approved.
///   - One token approves one line, not the whole bill.
/// </summary>
public class ApproveSupplierBillDiscrepancy_Command
    : IRequest<Result<ApproveSupplierBillDiscrepancy_Response>>
{
    public Guid SupplierBillLineItemId { get; set; }
    public Guid ApprovalTokenId { get; set; }
}

public class ApproveSupplierBillDiscrepancy_Response
{
    public Guid SupplierBillId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public int LinesApproved { get; set; }
    public int LinesRemaining { get; set; }
}

public class ApproveSupplierBillDiscrepancy_Validator
    : AbstractValidator<ApproveSupplierBillDiscrepancy_Command>
{
    public ApproveSupplierBillDiscrepancy_Validator()
    {
        RuleFor(x => x.SupplierBillLineItemId).NotEmpty();
        RuleFor(x => x.ApprovalTokenId).NotEmpty();
    }
}

public class ApproveSupplierBillDiscrepancy_Handler
    : IRequestHandler<ApproveSupplierBillDiscrepancy_Command, Result<ApproveSupplierBillDiscrepancy_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUserContext _user;

    public ApproveSupplierBillDiscrepancy_Handler(IAppDbContext db, ICurrentUserContext user)
    {
        _db = db; _user = user;
    }

    public async Task<Result<ApproveSupplierBillDiscrepancy_Response>> Handle(
        ApproveSupplierBillDiscrepancy_Command request, CancellationToken cancellationToken)
    {
        var tx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            // Load token under FOR UPDATE so two concurrent approvals cannot both consume it.
            var token = await _db.ApprovalTokens
                .FromSqlRaw("SELECT * FROM approval_tokens WHERE \"Id\" = {0} FOR UPDATE", request.ApprovalTokenId)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(cancellationToken);

            if (token is null)
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    "Approval token not found.");

            if (token.ConsumedAt.HasValue)
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    "Approval token has already been used.");

            if (token.ExpiresAt < DateTime.UtcNow)
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    "Approval token has expired. Request a fresh manager approval.");

            if (token.Purpose != ApprovalPurpose.BillDiscrepancy)
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    $"Approval token has wrong purpose ({token.Purpose}); expected BillDiscrepancy.");

            if (token.ReferenceEntityId != request.SupplierBillLineItemId)
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    "Approval token does not match this bill line.");

            // Load the bill line under FOR UPDATE so concurrent approvals serialize per line.
            var billLine = await _db.SupplierBillLineItems
                .FromSqlRaw("SELECT * FROM supplier_bill_line_items WHERE \"Id\" = {0} FOR UPDATE", request.SupplierBillLineItemId)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(cancellationToken);

            if (billLine is null)
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    "Supplier bill line not found.");

            if (billLine.MatchState != SupplierBillLineMatchState.DiscrepancyPendingApproval)
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    $"Bill line is in state {billLine.MatchState}; only DiscrepancyPendingApproval lines can be approved.");

            if (billLine.MatchedQuantity is null || billLine.MatchedUnitCost is null)
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    "Bill line is missing matched quantity or cost; cannot verify token payload.");

            // Recompute the payload hash from the CURRENT line values.
            var expectedHash = ApprovalPayloadHasher.ComputeBillDiscrepancyHash(
                billLine.Id,
                billLine.MatchedQuantity.Value,
                billLine.MatchedUnitCost.Value,
                billLine.BilledQuantity,
                billLine.BilledUnitCost);

            if (!string.Equals(expectedHash, token.ApprovedPayloadHash, StringComparison.OrdinalIgnoreCase))
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    "Bill line has changed since approval. Request a fresh manager approval.");

            // Consume token.
            token.ConsumedAt = DateTime.UtcNow;
            token.ReferenceEntityType = "SupplierBillLineItem";
            token.ReferenceEntityId = billLine.Id;

            // Approve the line.
            billLine.MatchState = SupplierBillLineMatchState.DiscrepancyApproved;
            billLine.DiscrepancyApprovalTokenId = token.Id;
            billLine.MatchResolvedAt = DateTime.UtcNow;
            billLine.MatchResolvedByUserId = _user.UserId;
            billLine.UpdatedAt = DateTime.UtcNow;

            // Load the bill to check whether every line is now postable.
            var bill = await _db.SupplierBills
                .Include(b => b.Lines)
                .FirstOrDefaultAsync(b => b.Id == billLine.SupplierBillId, cancellationToken);
            if (bill is null)
                return Result<ApproveSupplierBillDiscrepancy_Response>.Failure(
                    "Parent supplier bill not found.");

            var anyStillPending = bill.Lines.Any(l =>
                l.MatchState != SupplierBillLineMatchState.Matched
                && l.MatchState != SupplierBillLineMatchState.DiscrepancyApproved
                && l.Id != billLine.Id);

            var remaining = bill.Lines.Count(l =>
                l.MatchState == SupplierBillLineMatchState.DiscrepancyPendingApproval
                && l.Id != billLine.Id);

            if (!anyStillPending && bill.State == SupplierBillState.Disputed)
            {
                // All lines postable: transition bill to Posted and write ledger row.
                bill.State = SupplierBillState.Posted;
                bill.PostedAt = DateTime.UtcNow;
                bill.PostedByUserId = _user.UserId;
                bill.UpdatedAt = DateTime.UtcNow;
                // W3 slice 3: landed-cost allocation at posting, frozen with the rules used.
                BoutiquePOS.Application.Common.Purchasing.PurchaseCosting.Allocate(bill, bill.Lines.OrderBy(l => l.LineNumber).ToList(),
                    await BoutiquePOS.Application.Common.Purchasing.PurchaseCostingPolicy.ReadAsync(_db, bill.TenantId, cancellationToken));
                await BoutiquePOS.Application.Common.Purchasing.SupplierTerms.FreezeAsync(_db, bill, cancellationToken);   // W3 slice 4

                _db.SupplierLedgers.Add(new SupplierLedger
                {
                    TenantId = bill.TenantId,
                    SupplierId = bill.SupplierId,
                    MovementType = SupplierLedgerMovementType.BillPosted,
                    ReferenceId = bill.Id,
                    AmountDelta = bill.GrandTotal,
                    BalanceAfter = 0m,
                    Reason = $"Supplier bill {bill.BillNumber} posted after discrepancy approval",
                    CreatedByUserId = _user.UserId,
                    OccurredAt = DateTime.UtcNow,
                    CreatedAt = DateTime.UtcNow,
                });
            }

            await _db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);

            return Result<ApproveSupplierBillDiscrepancy_Response>.Success(
                new ApproveSupplierBillDiscrepancy_Response
                {
                    SupplierBillId = bill.Id,
                    BillNumber = bill.BillNumber,
                    State = bill.State.ToString(),
                    LinesApproved = bill.Lines.Count(l =>
                        l.MatchState == SupplierBillLineMatchState.DiscrepancyApproved
                        || l.MatchState == SupplierBillLineMatchState.Matched),
                    LinesRemaining = remaining,
                });
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
}