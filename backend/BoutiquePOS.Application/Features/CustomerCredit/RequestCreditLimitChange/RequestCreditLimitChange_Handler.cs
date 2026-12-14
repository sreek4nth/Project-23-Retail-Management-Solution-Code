using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Customer;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.CustomerCredit.RequestCreditLimitChange;

public class RequestCreditLimitChange_Handler
    : IRequestHandler<RequestCreditLimitChange_Command, Result<RequestCreditLimitChange_Response>>
{
    private const int PendingExpiryDays = 7;

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public RequestCreditLimitChange_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<RequestCreditLimitChange_Response>> Handle(
        RequestCreditLimitChange_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // Q2(a): only manager/owner can request a limit change.
        // C4 correction: compare against the role names actually issued at login.
        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Result<RequestCreditLimitChange_Response>.Failure(
                "Only a manager or owner can request a credit-limit change.");

        var customer = await _db.Customers
            .FirstOrDefaultAsync(c => c.Id == request.CustomerId && c.TenantId == tenantId, cancellationToken);
        if (customer is null)
            return Result<RequestCreditLimitChange_Response>.Failure("Customer not found.");

        if (request.RequestedAmount < 0m)
            return Result<RequestCreditLimitChange_Response>.Failure(
                "Requested amount must be zero or greater.");

        var existingPending = await _db.CreditLimitApprovals.AnyAsync(
            a => a.TenantId == tenantId
                 && a.CustomerId == request.CustomerId
                 && a.State == CreditLimitApprovalState.Pending,
            cancellationToken);
        if (existingPending)
            return Result<RequestCreditLimitChange_Response>.Failure(
                "A pending credit-limit request already exists for this customer.");

        var now = DateTime.UtcNow;
        var approval = new CreditLimitApproval
        {
            TenantId = tenantId,
            CustomerId = request.CustomerId,
            RequestedAmount = request.RequestedAmount,
            State = CreditLimitApprovalState.Pending,
            RequestedAt = now,
            RequestedByUserId = _user.UserId,
            ExpiresAt = now.AddDays(PendingExpiryDays),
            CreatedAt = now,
        };

        _db.CreditLimitApprovals.Add(approval);

        _audit.LogInTransaction(
            AuditAction.CreditLimitRequested,
            "CreditLimitApproval",
            $"Requested credit limit {request.RequestedAmount:0.00} for customer {request.CustomerId}.",
            approval.Id);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<RequestCreditLimitChange_Response>.Success(new RequestCreditLimitChange_Response
        {
            Id = approval.Id,
            CustomerId = approval.CustomerId,
            RequestedAmount = approval.RequestedAmount,
            State = approval.State.ToString(),
            RequestedAt = approval.RequestedAt,
            ExpiresAt = approval.ExpiresAt!.Value,
        });
    }
}