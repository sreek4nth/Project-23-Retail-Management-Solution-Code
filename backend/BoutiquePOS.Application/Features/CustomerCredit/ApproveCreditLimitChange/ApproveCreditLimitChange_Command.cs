using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.CustomerCredit.ApproveCreditLimitChange;

/// <summary>
/// Consumes a Purpose=CreditLimitChange approval token and transitions a Pending
/// credit-limit request to Approved. Mirrors ApproveSupplierBillDiscrepancy_Handler:
/// the token is locked with FOR UPDATE, purpose and reference entity are checked,
/// and the payload hash is recomputed from the current row values. Self-approval is
/// blocked at issuance time (IssueCreditLimitChangeToken), not here - by the time
/// we reach this handler, the approver is already known to be different from the
/// requester. See C4 ADR 004 D9, D11.
/// </summary>
public class ApproveCreditLimitChange_Command
    : IRequest<Result<ApproveCreditLimitChange_Response>>
{
    public Guid CreditLimitApprovalId { get; set; }
    public Guid ApprovalTokenId { get; set; }
    public decimal ApprovedAmount { get; set; }
}

public class ApproveCreditLimitChange_Response
{
    public Guid CreditLimitApprovalId { get; set; }
    public Guid CustomerId { get; set; }
    public string State { get; set; } = string.Empty;
    public decimal ApprovedAmount { get; set; }
    public DateTime ApprovedAt { get; set; }
}

public class ApproveCreditLimitChange_Validator
    : AbstractValidator<ApproveCreditLimitChange_Command>
{
    public ApproveCreditLimitChange_Validator()
    {
        RuleFor(x => x.CreditLimitApprovalId).NotEmpty();
        RuleFor(x => x.ApprovalTokenId).NotEmpty();
        RuleFor(x => x.ApprovedAmount)
            .GreaterThanOrEqualTo(0m).WithMessage("Approved amount must be zero or greater.");
    }
}

public class ApproveCreditLimitChange_Handler
    : IRequestHandler<ApproveCreditLimitChange_Command, Result<ApproveCreditLimitChange_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUserContext _user;

    public ApproveCreditLimitChange_Handler(IAppDbContext db, ICurrentUserContext user)
    {
        _db = db; _user = user;
    }

    public async Task<Result<ApproveCreditLimitChange_Response>> Handle(
        ApproveCreditLimitChange_Command request, CancellationToken cancellationToken)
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
                return Result<ApproveCreditLimitChange_Response>.Failure(
                    "Approval token not found.");

            if (token.ConsumedAt.HasValue)
                return Result<ApproveCreditLimitChange_Response>.Failure(
                    "Approval token has already been used.");

            if (token.ExpiresAt < DateTime.UtcNow)
                return Result<ApproveCreditLimitChange_Response>.Failure(
                    "Approval token has expired. Request a fresh manager approval.");

            if (token.Purpose != ApprovalPurpose.CreditLimitChange)
                return Result<ApproveCreditLimitChange_Response>.Failure(
                    $"Approval token has wrong purpose ({token.Purpose}); expected CreditLimitChange.");

            if (token.ReferenceEntityId != request.CreditLimitApprovalId)
                return Result<ApproveCreditLimitChange_Response>.Failure(
                    "Approval token does not match this credit-limit request.");

            // Load the approval row under FOR UPDATE so concurrent state changes serialize.
            var approval = await _db.CreditLimitApprovals
                .FromSqlRaw("SELECT * FROM credit_limit_approvals WHERE \"Id\" = {0} FOR UPDATE", request.CreditLimitApprovalId)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(cancellationToken);

            if (approval is null)
                return Result<ApproveCreditLimitChange_Response>.Failure(
                    "Credit-limit request not found.");

            if (approval.State != CreditLimitApprovalState.Pending)
                return Result<ApproveCreditLimitChange_Response>.Failure(
                    $"Credit-limit request is in state {approval.State}; only Pending requests can be approved.");

            if (approval.ExpiresAt.HasValue && approval.ExpiresAt.Value < DateTime.UtcNow)
                return Result<ApproveCreditLimitChange_Response>.Failure(
                    "Credit-limit request has expired. Submit a fresh request.");

            // Recompute the payload hash from CURRENT row values plus the caller-supplied
            // approved amount. If the amount differs from what the manager authorized at
            // issuance time, the hash mismatches and we reject.
            var expectedHash = ApprovalPayloadHasher.ComputeCreditLimitChangeHash(
                approval.Id,
                approval.RequestedAmount,
                request.ApprovedAmount);

            if (!string.Equals(expectedHash, token.ApprovedPayloadHash, StringComparison.OrdinalIgnoreCase))
                return Result<ApproveCreditLimitChange_Response>.Failure(
                    "Approved amount does not match what the manager authorized. Request a fresh approval.");

            // Consume the token.
            token.ConsumedAt = DateTime.UtcNow;

            // Transition the approval row to Approved.
            approval.State = CreditLimitApprovalState.Approved;
            approval.ApprovedAmount = request.ApprovedAmount;
            approval.ApprovedAt = DateTime.UtcNow;
            approval.ApprovedByUserId = token.ManagerUserId;
            approval.ApprovalTokenId = token.Id;
            approval.ExpiresAt = null;
            approval.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);

            return Result<ApproveCreditLimitChange_Response>.Success(
                new ApproveCreditLimitChange_Response
                {
                    CreditLimitApprovalId = approval.Id,
                    CustomerId = approval.CustomerId,
                    State = approval.State.ToString(),
                    ApprovedAmount = approval.ApprovedAmount!.Value,
                    ApprovedAt = approval.ApprovedAt!.Value,
                });
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
}