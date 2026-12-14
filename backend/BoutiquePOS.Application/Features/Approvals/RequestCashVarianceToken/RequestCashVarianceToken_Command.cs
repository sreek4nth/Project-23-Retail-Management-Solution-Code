using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Approvals.RequestCashVarianceToken;

/// <summary>
/// Issues a Purpose=CashVarianceException approval token for a shift close whose
/// variance exceeds the cashier limit (ADR 005 D6). The manager approves the
/// exact (shiftId, expectedCash, countedCash, variance, reason) tuple: ExpectedCash
/// is computed by the system, not supplied by the client, and Variance is derived
/// from CountedCash - ExpectedCash. Consumed by CloseShift_Handler. Mirrors
/// IssueCollectionReversalToken (inline PIN verification, single-use 60s token).
/// </summary>
public class RequestCashVarianceToken_Command
    : IRequest<Result<RequestCashVarianceToken_Response>>
{
    public string  ManagerEmail   { get; set; } = string.Empty;
    public string  Pin            { get; set; } = string.Empty;
    public Guid    ShiftId        { get; set; }
    public decimal CountedCash    { get; set; }
    public string? VarianceReason { get; set; }
}

public class RequestCashVarianceToken_Response
{
    public Guid     ApprovalTokenId { get; set; }
    public string   ManagerName     { get; set; } = string.Empty;
    public DateTime ExpiresAt       { get; set; }
    public decimal  ExpectedCash    { get; set; }
    public decimal  Variance        { get; set; }
}

public class RequestCashVarianceToken_Validator
    : AbstractValidator<RequestCashVarianceToken_Command>
{
    public RequestCashVarianceToken_Validator()
    {
        RuleFor(x => x.ManagerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.Pin).NotEmpty().Matches(@"^\d{4,6}$");
        RuleFor(x => x.ShiftId).NotEmpty();
        RuleFor(x => x.CountedCash).GreaterThanOrEqualTo(0);
        RuleFor(x => x.VarianceReason).MaximumLength(500);
    }
}

public class RequestCashVarianceToken_Handler
    : IRequestHandler<RequestCashVarianceToken_Command, Result<RequestCashVarianceToken_Response>>
{
    private const int TokenLifetimeSeconds = 60;
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext               _db;
    private readonly ITenantContext              _tenant;
    private readonly ICurrentUserContext         _user;
    private readonly IPasswordHasher             _passwordHasher;
    private readonly IDailyReconciliationService _reconciliation;

    public RequestCashVarianceToken_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user,
        IPasswordHasher passwordHasher, IDailyReconciliationService reconciliation)
    {
        _db = db; _tenant = tenant; _user = user;
        _passwordHasher = passwordHasher; _reconciliation = reconciliation;
    }

    public async Task<Result<RequestCashVarianceToken_Response>> Handle(
        RequestCashVarianceToken_Command request, CancellationToken cancellationToken)
    {
        var tenantId  = _tenant.TenantId;
        var cashierId = _user.UserId;

        var shift = await _db.Shifts
            .FirstOrDefaultAsync(s => s.Id == request.ShiftId && s.TenantId == tenantId, cancellationToken);
        if (shift is null)
            return Result<RequestCashVarianceToken_Response>.Failure("Shift not found.");
        if (shift.Status != ShiftStatus.Open)
            return Result<RequestCashVarianceToken_Response>.Failure(
                "Shift is not open; a variance token applies only to an open shift being closed.");

        var manager = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == tenantId, cancellationToken);
        if (manager is null)
            return Result<RequestCashVarianceToken_Response>.Failure("Manager not found.");

        if (manager.Role != UserRole.StoreManager
            && manager.Role != UserRole.BoutiqueOwner
            && manager.Role != UserRole.SuperAdmin)
            return Result<RequestCashVarianceToken_Response>.Failure(
                "This user cannot approve. Only managers and owners can.");

        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<RequestCashVarianceToken_Response>.Failure(
                $"Manager account is locked. Try again in {remaining} minute(s).");
        }

        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<RequestCashVarianceToken_Response>.Failure(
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
            return Result<RequestCashVarianceToken_Response>.Failure("Invalid PIN.");
        }

        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        var expectedCash = await _reconciliation.ComputeExpectedCashAsync(shift.Id, cancellationToken);
        var variance     = request.CountedCash - expectedCash;

        if (variance != 0m && string.IsNullOrWhiteSpace(request.VarianceReason))
            return Result<RequestCashVarianceToken_Response>.Failure(
                "Variance reason is required when counted cash differs from expected cash.");

        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId            = tenantId,
            CashierUserId       = cashierId,
            ManagerUserId       = manager.Id,
            Purpose             = ApprovalPurpose.CashVarianceException,
            ReferenceEntityType = "ShiftClose",
            ReferenceEntityId   = null,
            IssuedAt            = now,
            ExpiresAt           = now.AddSeconds(TokenLifetimeSeconds),
        };
        token.ApprovedPayloadHash = ApprovalPayloadHasher.ComputeCashVarianceHash(
            shift.Id, expectedCash, request.CountedCash, variance, request.VarianceReason);

        _db.ApprovalTokens.Add(token);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<RequestCashVarianceToken_Response>.Success(
            new RequestCashVarianceToken_Response
            {
                ApprovalTokenId = token.Id,
                ManagerName     = manager.FullName,
                ExpiresAt       = token.ExpiresAt,
                ExpectedCash    = expectedCash,
                Variance        = variance,
            });
    }
}