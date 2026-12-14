using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.CustomerCredit.SweepExpiredCreditLimitRequests;

/// <summary>
/// Transitions all Pending credit-limit requests whose ExpiresAt is in the past
/// to Expired. Idempotent. Phase E will wire this to a scheduled job; for now it
/// is callable directly from tests and from an admin-only endpoint.
/// See C4 ADR 004 D9.
/// </summary>
public class SweepExpiredCreditLimitRequests_Command
    : IRequest<Result<SweepExpiredCreditLimitRequests_Response>>
{
}

public class SweepExpiredCreditLimitRequests_Response
{
    public int ExpiredCount { get; set; }
}

public class SweepExpiredCreditLimitRequests_Handler
    : IRequestHandler<SweepExpiredCreditLimitRequests_Command, Result<SweepExpiredCreditLimitRequests_Response>>
{
    private readonly IAppDbContext _db;
    private readonly IAuditLogService _audit;

    public SweepExpiredCreditLimitRequests_Handler(IAppDbContext db, IAuditLogService audit)
    {
        _db = db; _audit = audit;
    }

    public async Task<Result<SweepExpiredCreditLimitRequests_Response>> Handle(
        SweepExpiredCreditLimitRequests_Command request, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var due = await _db.CreditLimitApprovals
            .Where(a => a.State == CreditLimitApprovalState.Pending
                     && a.ExpiresAt != null
                     && a.ExpiresAt < now)
            .ToListAsync(cancellationToken);

        foreach (var approval in due)
        {
            approval.State = CreditLimitApprovalState.Expired;
            approval.UpdatedAt = now;

            _audit.LogInTransaction(
                AuditAction.CreditLimitExpired,
                "CreditLimitApproval",
                $"Credit-limit request for customer {approval.CustomerId} expired.",
                approval.Id);
        }

        if (due.Count > 0)
            await _db.SaveChangesAsync(cancellationToken);

        return Result<SweepExpiredCreditLimitRequests_Response>.Success(
            new SweepExpiredCreditLimitRequests_Response
            {
                ExpiredCount = due.Count,
            });
    }
}