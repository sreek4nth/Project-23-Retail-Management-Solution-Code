using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.CustomerCredit.IssueCreditLimitChangeToken;

/// <summary>
/// Issues a Purpose=CreditLimitChange approval token bound to a specific
/// CreditLimitApproval request and a specific approved amount. Mirrors
/// IssueSupplierBillDiscrepancyToken_Handler: the manager is verified by
/// email + PIN, and the payload hash binds the token to the amount being
/// authorized. Consumed by ApproveCreditLimitChange_Handler.
/// See C4 ADR 004 D9, D11.
/// </summary>
public class IssueCreditLimitChangeToken_Command
    : IRequest<Result<IssueCreditLimitChangeToken_Response>>
{
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin { get; set; } = string.Empty;
    public Guid CreditLimitApprovalId { get; set; }
    public decimal ApprovedAmount { get; set; }
}

public class IssueCreditLimitChangeToken_Response
{
    public Guid ApprovalTokenId { get; set; }
    public string ManagerName { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

public class IssueCreditLimitChangeToken_Validator
    : AbstractValidator<IssueCreditLimitChangeToken_Command>
{
    public IssueCreditLimitChangeToken_Validator()
    {
        RuleFor(x => x.ManagerEmail)
            .NotEmpty().WithMessage("Manager email is required.")
            .EmailAddress().WithMessage("Manager email is not valid.");
        RuleFor(x => x.Pin)
            .NotEmpty().WithMessage("PIN is required.")
            .Matches(@"^\d{4,6}$").WithMessage("PIN must be 4 to 6 digits.");
        RuleFor(x => x.CreditLimitApprovalId).NotEmpty();
        RuleFor(x => x.ApprovedAmount)
            .GreaterThanOrEqualTo(0m).WithMessage("Approved amount must be zero or greater.");
    }
}

public class IssueCreditLimitChangeToken_Handler
    : IRequestHandler<IssueCreditLimitChangeToken_Command, Result<IssueCreditLimitChangeToken_Response>>
{
    private const int TokenLifetimeSeconds = 60;
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher _passwordHasher;

    // C4 NEW-5: the approving manager must belong to the caller's shop.
    private readonly ITenantContext _tenant;

    public IssueCreditLimitChangeToken_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IPasswordHasher passwordHasher)
    {
        _db = db; _tenant = tenant; _user = user; _passwordHasher = passwordHasher;
    }

    public async Task<Result<IssueCreditLimitChangeToken_Response>> Handle(
        IssueCreditLimitChangeToken_Command request, CancellationToken cancellationToken)
    {
        var cashierId = _user.UserId;

        var manager = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == _tenant.TenantId, cancellationToken);
        if (manager is null)
            return Result<IssueCreditLimitChangeToken_Response>.Failure("Manager not found.");

        if (manager.Role != UserRole.StoreManager
            && manager.Role != UserRole.BoutiqueOwner
            && manager.Role != UserRole.SuperAdmin)
            return Result<IssueCreditLimitChangeToken_Response>.Failure(
                "This user cannot approve. Only managers and owners can.");

        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<IssueCreditLimitChangeToken_Response>.Failure(
                $"Manager account is locked. Try again in {remaining} minute(s).");
        }

        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<IssueCreditLimitChangeToken_Response>.Failure(
                "Manager has not set a PIN. Ask them to set one via the PIN settings.");

        if (!_passwordHasher.Verify(request.Pin, manager.PinHash))
        {
            manager.FailedLoginCount += 1;
            if (manager.FailedLoginCount >= MaxFailedAttempts)
            {
                manager.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                manager.FailedLoginCount = 0;
            }
            await _db.SaveChangesAsync(cancellationToken);
            return Result<IssueCreditLimitChangeToken_Response>.Failure("Invalid PIN.");
        }

        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        var approval = await _db.CreditLimitApprovals
            .FirstOrDefaultAsync(a => a.Id == request.CreditLimitApprovalId, cancellationToken);
        if (approval is null)
            return Result<IssueCreditLimitChangeToken_Response>.Failure(
                "Credit-limit approval not found.");

        if (approval.State != CreditLimitApprovalState.Pending)
            return Result<IssueCreditLimitChangeToken_Response>.Failure(
                $"Credit-limit request is in state {approval.State}; only Pending requests can be approved.");

        if (approval.ExpiresAt.HasValue && approval.ExpiresAt.Value < DateTime.UtcNow)
            return Result<IssueCreditLimitChangeToken_Response>.Failure(
                "Credit-limit request has expired. Submit a fresh request.");

        // Q4(a): the approver cannot be the same person who requested the change.
        if (manager.Id == approval.RequestedByUserId)
            return Result<IssueCreditLimitChangeToken_Response>.Failure(
                "You cannot approve your own credit-limit request.");

        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId = _tenant.TenantId,
            CashierUserId = cashierId,
            ManagerUserId = manager.Id,
            Purpose = ApprovalPurpose.CreditLimitChange,
            ReferenceEntityType = "CreditLimitApproval",
            ReferenceEntityId = approval.Id,
            IssuedAt = now,
            ExpiresAt = now.AddSeconds(TokenLifetimeSeconds),
        };
        token.ApprovedPayloadHash = ApprovalPayloadHasher.ComputeCreditLimitChangeHash(
            approval.Id,
            approval.RequestedAmount,
            request.ApprovedAmount);

        // C4 NEW-4: supersede expired unused tokens for this entity; refuse readably
        // if a valid one is still pending (instead of a unique-index violation).
        var pendingError = await ApprovalTokenIssuance.PrepareForIssueAsync(_db, token, cancellationToken);
        if (pendingError is not null)
            return Result<IssueCreditLimitChangeToken_Response>.Failure(pendingError, "approval_pending");

        _db.ApprovalTokens.Add(token);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<IssueCreditLimitChangeToken_Response>.Success(
            new IssueCreditLimitChangeToken_Response
            {
                ApprovalTokenId = token.Id,
                ManagerName = manager.FullName,
                ExpiresAt = token.ExpiresAt,
            });
    }
}