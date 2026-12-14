using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Collections.IssueCollectionReversalToken;

/// <summary>
/// Issues a Purpose=CollectionReversal approval token bound to a specific
/// CustomerCollection. Mirrors IssueSupplierBillDiscrepancyToken: manager verified
/// by email + PIN. Consumed by ReverseCollection_Handler. See C4 ADR 004 D8, D11.
/// </summary>
public class IssueCollectionReversalToken_Command
    : IRequest<Result<IssueCollectionReversalToken_Response>>
{
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin { get; set; } = string.Empty;
    public Guid CustomerCollectionId { get; set; }
}

public class IssueCollectionReversalToken_Response
{
    public Guid ApprovalTokenId { get; set; }
    public string ManagerName { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

public class IssueCollectionReversalToken_Validator
    : AbstractValidator<IssueCollectionReversalToken_Command>
{
    public IssueCollectionReversalToken_Validator()
    {
        RuleFor(x => x.ManagerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.Pin).NotEmpty().Matches(@"^\d{4,6}$");
        RuleFor(x => x.CustomerCollectionId).NotEmpty();
    }
}

public class IssueCollectionReversalToken_Handler
    : IRequestHandler<IssueCollectionReversalToken_Command, Result<IssueCollectionReversalToken_Response>>
{
    private const int TokenLifetimeSeconds = 60;
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher _passwordHasher;

    // C4 NEW-5: the approving manager must belong to the caller's shop.
    private readonly ITenantContext _tenant;

    public IssueCollectionReversalToken_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IPasswordHasher passwordHasher)
    {
        _db = db; _tenant = tenant; _user = user; _passwordHasher = passwordHasher;
    }

    public async Task<Result<IssueCollectionReversalToken_Response>> Handle(
        IssueCollectionReversalToken_Command request, CancellationToken cancellationToken)
    {
        var cashierId = _user.UserId;

        var manager = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == _tenant.TenantId, cancellationToken);
        if (manager is null)
            return Result<IssueCollectionReversalToken_Response>.Failure("Manager not found.");

        if (manager.Role != UserRole.StoreManager
            && manager.Role != UserRole.BoutiqueOwner
            && manager.Role != UserRole.SuperAdmin)
            return Result<IssueCollectionReversalToken_Response>.Failure(
                "This user cannot approve. Only managers and owners can.");

        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<IssueCollectionReversalToken_Response>.Failure(
                $"Manager account is locked. Try again in {remaining} minute(s).");
        }

        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<IssueCollectionReversalToken_Response>.Failure(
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
            return Result<IssueCollectionReversalToken_Response>.Failure("Invalid PIN.");
        }

        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        var collection = await _db.CustomerCollections
            .FirstOrDefaultAsync(c => c.Id == request.CustomerCollectionId, cancellationToken);
        if (collection is null)
            return Result<IssueCollectionReversalToken_Response>.Failure(
                "Collection not found.");

        if (collection.ReversedAt.HasValue)
            return Result<IssueCollectionReversalToken_Response>.Failure(
                "Collection has already been reversed.");

        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId = _tenant.TenantId,
            CashierUserId = cashierId,
            ManagerUserId = manager.Id,
            Purpose = ApprovalPurpose.CollectionReversal,
            ReferenceEntityType = "CustomerCollection",
            ReferenceEntityId = collection.Id,
            IssuedAt = now,
            ExpiresAt = now.AddSeconds(TokenLifetimeSeconds),
        };

        token.ApprovedPayloadHash = ApprovalPayloadHasher.ComputeCollectionReversalHash(
            collection.Id,
            collection.Amount);

        // C4 NEW-4: supersede expired unused tokens for this entity; refuse readably
        // if a valid one is still pending (instead of a unique-index violation).
        var pendingError = await ApprovalTokenIssuance.PrepareForIssueAsync(_db, token, cancellationToken);
        if (pendingError is not null)
            return Result<IssueCollectionReversalToken_Response>.Failure(pendingError, "approval_pending");

        _db.ApprovalTokens.Add(token);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<IssueCollectionReversalToken_Response>.Success(
            new IssueCollectionReversalToken_Response
            {
                ApprovalTokenId = token.Id,
                ManagerName = manager.FullName,
                ExpiresAt = token.ExpiresAt,
            });
    }
}