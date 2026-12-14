using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.SupplierBills;

/// <summary>
/// Issues a Purpose=BillDiscrepancy approval token bound to a specific
/// SupplierBillLineItem. Mirrors VerifyManagerPin_Handler's PIN verification and
/// lockout, but the payload hash is the line's matched/billed quantities and
/// costs (not a sale cart). The token is consumed by
/// ApproveSupplierBillDiscrepancy_Handler.
/// </summary>
public class IssueSupplierBillDiscrepancyToken_Command
    : IRequest<Result<IssueSupplierBillDiscrepancyToken_Response>>
{
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin { get; set; } = string.Empty;
    public Guid SupplierBillLineItemId { get; set; }
}

public class IssueSupplierBillDiscrepancyToken_Response
{
    public Guid ApprovalTokenId { get; set; }
    public string ManagerName { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

public class IssueSupplierBillDiscrepancyToken_Validator
    : AbstractValidator<IssueSupplierBillDiscrepancyToken_Command>
{
    public IssueSupplierBillDiscrepancyToken_Validator()
    {
        RuleFor(x => x.ManagerEmail)
            .NotEmpty().WithMessage("Manager email is required.")
            .EmailAddress().WithMessage("Manager email is not valid.");
        RuleFor(x => x.Pin)
            .NotEmpty().WithMessage("PIN is required.")
            .Matches(@"^\d{4,6}$").WithMessage("PIN must be 4 to 6 digits.");
        RuleFor(x => x.SupplierBillLineItemId).NotEmpty();
    }
}

public class IssueSupplierBillDiscrepancyToken_Handler
    : IRequestHandler<IssueSupplierBillDiscrepancyToken_Command, Result<IssueSupplierBillDiscrepancyToken_Response>>
{
    private const int TokenLifetimeSeconds = 60;
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher _passwordHasher;

    // C4 NEW-5: the approving manager must belong to the caller's shop.
    private readonly ITenantContext _tenant;

    public IssueSupplierBillDiscrepancyToken_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IPasswordHasher passwordHasher)
    {
        _db = db; _tenant = tenant; _user = user; _passwordHasher = passwordHasher;
    }

    public async Task<Result<IssueSupplierBillDiscrepancyToken_Response>> Handle(
        IssueSupplierBillDiscrepancyToken_Command request, CancellationToken cancellationToken)
    {
        var cashierId = _user.UserId;

        var manager = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == _tenant.TenantId, cancellationToken);
        if (manager is null)
            return Result<IssueSupplierBillDiscrepancyToken_Response>.Failure("Manager not found.");

        if (manager.Role != UserRole.StoreManager
            && manager.Role != UserRole.BoutiqueOwner
            && manager.Role != UserRole.SuperAdmin)
            return Result<IssueSupplierBillDiscrepancyToken_Response>.Failure(
                "This user cannot approve. Only managers and owners can.");

        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<IssueSupplierBillDiscrepancyToken_Response>.Failure(
                $"Manager account is locked. Try again in {remaining} minute(s).");
        }

        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<IssueSupplierBillDiscrepancyToken_Response>.Failure(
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
            return Result<IssueSupplierBillDiscrepancyToken_Response>.Failure("Invalid PIN.");
        }

        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        // Load the line and confirm it is in a state that needs approval.
        var billLine = await _db.SupplierBillLineItems
            .FirstOrDefaultAsync(l => l.Id == request.SupplierBillLineItemId, cancellationToken);
        if (billLine is null)
            return Result<IssueSupplierBillDiscrepancyToken_Response>.Failure(
                "Supplier bill line not found.");

        if (billLine.MatchState != SupplierBillLineMatchState.DiscrepancyPendingApproval)
            return Result<IssueSupplierBillDiscrepancyToken_Response>.Failure(
                $"Bill line is in state {billLine.MatchState}; only DiscrepancyPendingApproval lines can be approved.");

        if (billLine.MatchedQuantity is null || billLine.MatchedUnitCost is null)
            return Result<IssueSupplierBillDiscrepancyToken_Response>.Failure(
                "Bill line is missing matched quantity or cost; cannot issue discrepancy token.");

        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId = _tenant.TenantId,
            CashierUserId = cashierId,
            ManagerUserId = manager.Id,
            Purpose = ApprovalPurpose.BillDiscrepancy,
            ReferenceEntityType = "SupplierBillLineItem",
            ReferenceEntityId = billLine.Id,
            IssuedAt = now,
            ExpiresAt = now.AddSeconds(TokenLifetimeSeconds),
        };
        token.ApprovedPayloadHash = ApprovalPayloadHasher.ComputeBillDiscrepancyHash(
            billLine.Id,
            billLine.MatchedQuantity.Value,
            billLine.MatchedUnitCost.Value,
            billLine.BilledQuantity,
            billLine.BilledUnitCost);

        // C4 NEW-4: supersede expired unused tokens for this entity; refuse readably
        // if a valid one is still pending (instead of a unique-index violation).
        var pendingError = await ApprovalTokenIssuance.PrepareForIssueAsync(_db, token, cancellationToken);
        if (pendingError is not null)
            return Result<IssueSupplierBillDiscrepancyToken_Response>.Failure(pendingError, "approval_pending");

        _db.ApprovalTokens.Add(token);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<IssueSupplierBillDiscrepancyToken_Response>.Success(
            new IssueSupplierBillDiscrepancyToken_Response
            {
                ApprovalTokenId = token.Id,
                ManagerName = manager.FullName,
                ExpiresAt = token.ExpiresAt,
            });
    }
}