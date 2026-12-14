using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Approvals.RequestShiftReopenToken;

public class RequestShiftReopenToken_Command
    : IRequest<Result<RequestShiftReopenToken_Response>>
{
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin          { get; set; } = string.Empty;
    public Guid   ShiftId      { get; set; }
    public string Reason       { get; set; } = string.Empty;
}

public class RequestShiftReopenToken_Response
{
    public Guid     ApprovalTokenId { get; set; }
    public string   ManagerName     { get; set; } = string.Empty;
    public DateTime ExpiresAt       { get; set; }
}

public class RequestShiftReopenToken_Validator
    : AbstractValidator<RequestShiftReopenToken_Command>
{
    public RequestShiftReopenToken_Validator()
    {
        RuleFor(x => x.ManagerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.Pin).NotEmpty().Matches(@"^\d{4,6}$");
        RuleFor(x => x.ShiftId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

public class RequestShiftReopenToken_Handler
    : IRequestHandler<RequestShiftReopenToken_Command, Result<RequestShiftReopenToken_Response>>
{
    private const int TokenLifetimeSeconds = 60;
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher     _passwordHasher;

    public RequestShiftReopenToken_Handler(
        IAppDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IPasswordHasher passwordHasher)
    {
        _db = db; _tenant = tenant; _user = user; _passwordHasher = passwordHasher;
    }

    public async Task<Result<RequestShiftReopenToken_Response>> Handle(
        RequestShiftReopenToken_Command request, CancellationToken cancellationToken)
    {
        var tenantId  = _tenant.TenantId;
        var cashierId = _user.UserId;

        var shift = await _db.Shifts
            .FirstOrDefaultAsync(s => s.Id == request.ShiftId && s.TenantId == tenantId, cancellationToken);
        if (shift is null)
            return Result<RequestShiftReopenToken_Response>.Failure("Shift not found.");
        if (shift.Status != ShiftStatus.Closed)
            return Result<RequestShiftReopenToken_Response>.Failure(
                "Shift is not closed; a reopen token applies only to a closed shift.");
        var manager = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == tenantId, cancellationToken);
        if (manager is null)
            return Result<RequestShiftReopenToken_Response>.Failure("Manager not found.");

        if (manager.Role != UserRole.StoreManager
            && manager.Role != UserRole.BoutiqueOwner
            && manager.Role != UserRole.SuperAdmin)
            return Result<RequestShiftReopenToken_Response>.Failure(
                "This user cannot approve. Only managers and owners can.");

        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<RequestShiftReopenToken_Response>.Failure(
                $"Manager account is locked. Try again in {remaining} minute(s).");
        }

        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<RequestShiftReopenToken_Response>.Failure(
                "Manager has not set a PIN.");

        if (!_passwordHasher.Verify(request.Pin, manager.PinHash))
        {
            manager.FailedLoginCount += 1;
            if (manager.FailedLoginCount >= MaxFailedAttempts)
            {
                manager.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                manager.FailedLoginCount = 0;
            }
            await _db.SaveChangesAsync(cancellationToken);
            return Result<RequestShiftReopenToken_Response>.Failure("Invalid PIN.");
        }

        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId            = tenantId,
            CashierUserId       = cashierId,
            ManagerUserId       = manager.Id,
            Purpose             = ApprovalPurpose.ShiftReopen,
            ReferenceEntityType = "Shift",
            ReferenceEntityId   = shift.Id,
            IssuedAt            = now,
            ExpiresAt           = now.AddSeconds(TokenLifetimeSeconds),
        };
        token.ApprovedPayloadHash = ApprovalPayloadHasher.ComputeShiftReopenHash(
            shift.Id, request.Reason);

        // C4 NEW-4: supersede expired unused tokens for this entity; refuse readably
        // if a valid one is still pending (instead of a unique-index violation).
        var pendingError = await ApprovalTokenIssuance.PrepareForIssueAsync(_db, token, cancellationToken);
        if (pendingError is not null)
            return Result<RequestShiftReopenToken_Response>.Failure(pendingError, "approval_pending");

        _db.ApprovalTokens.Add(token);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<RequestShiftReopenToken_Response>.Success(
            new RequestShiftReopenToken_Response
            {
                ApprovalTokenId = token.Id,
                ManagerName     = manager.FullName,
                ExpiresAt       = token.ExpiresAt,
            });
    }
}