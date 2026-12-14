using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.CustomerCredit.RejectCreditLimitChange;

/// <summary>
/// Rejects a Pending credit-limit request. No approval token required - rejecting
/// grants nothing, it removes a pending request. Manager/owner role check only.
/// See C4 ADR 004 D9.
/// </summary>
public class RejectCreditLimitChange_Command
    : IRequest<Result<RejectCreditLimitChange_Response>>
{
    public Guid CreditLimitApprovalId { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class RejectCreditLimitChange_Response
{
    public Guid CreditLimitApprovalId { get; set; }
    public string State { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public class RejectCreditLimitChange_Validator
    : AbstractValidator<RejectCreditLimitChange_Command>
{
    public RejectCreditLimitChange_Validator()
    {
        RuleFor(x => x.CreditLimitApprovalId).NotEmpty();
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Rejection reason is required.")
            .MaximumLength(500);
    }
}

public class RejectCreditLimitChange_Handler
    : IRequestHandler<RejectCreditLimitChange_Command, Result<RejectCreditLimitChange_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public RejectCreditLimitChange_Handler(IAppDbContext db, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _user = user; _audit = audit;
    }

    public async Task<Result<RejectCreditLimitChange_Response>> Handle(
        RejectCreditLimitChange_Command request, CancellationToken cancellationToken)
    {
        // C4 correction: compare against the role names actually issued at login.
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<RejectCreditLimitChange_Response>.Failure(
                "Only a manager or owner can reject a credit-limit request.");

        var approval = await _db.CreditLimitApprovals
            .FirstOrDefaultAsync(a => a.Id == request.CreditLimitApprovalId, cancellationToken);
        if (approval is null)
            return Result<RejectCreditLimitChange_Response>.Failure(
                "Credit-limit request not found.");

        if (approval.State != CreditLimitApprovalState.Pending)
            return Result<RejectCreditLimitChange_Response>.Failure(
                $"Credit-limit request is in state {approval.State}; only Pending requests can be rejected.");

        approval.State = CreditLimitApprovalState.Rejected;
        approval.RejectionReason = request.Reason.Trim();
        approval.ApprovedAt = null;
        approval.ApprovedByUserId = null;
        approval.ApprovedAmount = null;
        approval.UpdatedAt = DateTime.UtcNow;

        _audit.LogInTransaction(
            AuditAction.CreditLimitRejected,
            "CreditLimitApproval",
            $"Rejected credit-limit request for customer {approval.CustomerId}. Reason: {approval.RejectionReason}",
            approval.Id);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<RejectCreditLimitChange_Response>.Success(
            new RejectCreditLimitChange_Response
            {
                CreditLimitApprovalId = approval.Id,
                State = approval.State.ToString(),
                Reason = approval.RejectionReason!,
            });
    }
}