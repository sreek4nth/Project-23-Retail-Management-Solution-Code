using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.DamagedStock;

/// <summary>
/// Issues the manager-PIN approval token that DisposeStock_Handler requires for
/// Sellable->Quarantined, any ->WrittenOff, or any ->Sellable (reinstatement)
/// dispositions. Mirrors RequestSaleVoidToken_Command's pattern: 60-second
/// single-use token, payload hash bound to the exact variant/quantity/direction/
/// reason, no ReferenceEntity at issuance (consumption links it). The manager
/// lookup is tenant-scoped from the start (NEW-5: a manager in another shop,
/// even with their own valid PIN, must not be able to approve here).
/// </summary>
public class RequestDamagedStockToken_Command : IRequest<Result<RequestDamagedStockToken_Response>>
{
    public Guid   ProductVariantId { get; set; }
    public decimal Quantity        { get; set; }
    public string  From            { get; set; } = string.Empty;
    public string  To              { get; set; } = string.Empty;
    public string  Reason          { get; set; } = string.Empty;
    public string  ManagerEmail    { get; set; } = string.Empty;
    public string  Pin             { get; set; } = string.Empty;
}

public class RequestDamagedStockToken_Response
{
    public Guid     ApprovalTokenId { get; set; }
    public string   ManagerName     { get; set; } = string.Empty;
    public DateTime ExpiresAt       { get; set; }
}

public class RequestDamagedStockToken_Validator : AbstractValidator<RequestDamagedStockToken_Command>
{
    private static readonly string[] ValidDispositions =
        { "Sellable", "Damaged", "Quarantined", "WrittenOff" };

    public RequestDamagedStockToken_Validator()
    {
        RuleFor(x => x.ProductVariantId).NotEmpty();
        RuleFor(x => x.Quantity).GreaterThan(0m);
        RuleFor(x => x.From).Must(v => ValidDispositions.Contains(v))
            .WithMessage("From must be one of: Sellable, Damaged, Quarantined, WrittenOff.");
        RuleFor(x => x.To).Must(v => ValidDispositions.Contains(v))
            .WithMessage("To must be one of: Sellable, Damaged, Quarantined, WrittenOff.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.ManagerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.Pin).NotEmpty().Matches(@"^\d{4,6}$");
    }
}

public class RequestDamagedStockToken_Handler
    : IRequestHandler<RequestDamagedStockToken_Command, Result<RequestDamagedStockToken_Response>>
{
    private const int TokenLifetimeSeconds = 60;
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher _passwordHasher;

    public RequestDamagedStockToken_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IPasswordHasher passwordHasher)
    {
        _db = db; _tenant = tenant; _user = user; _passwordHasher = passwordHasher;
    }

    public async Task<Result<RequestDamagedStockToken_Response>> Handle(
        RequestDamagedStockToken_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        if (request.From == request.To)
            return Result<RequestDamagedStockToken_Response>.Failure("From and To dispositions must differ.");
        if (request.From == "WrittenOff")
            return Result<RequestDamagedStockToken_Response>.Failure("WrittenOff is terminal; no further disposition is allowed.");
        if (request.To == "Quarantined" && request.From != "Sellable")
            return Result<RequestDamagedStockToken_Response>.Failure("Only Sellable stock can move into Quarantined.");
        if (request.From == "Quarantined" && request.To == "Damaged")
            return Result<RequestDamagedStockToken_Response>.Failure("Quarantined cannot move to Damaged; use WriteOff or Reinstatement.");

        var requiresApproval =
            (request.From == "Sellable" && request.To == "Quarantined")
            || request.To == "WrittenOff"
            || (request.To == "Sellable" && request.From != "Sellable");
        if (!requiresApproval)
            return Result<RequestDamagedStockToken_Response>.Failure(
                $"Disposition {request.From} -> {request.To} does not require manager approval.");

        var variantExists = await _db.ProductVariants.AsNoTracking()
            .AnyAsync(v => v.Id == request.ProductVariantId && v.TenantId == tenantId, cancellationToken);
        if (!variantExists)
            return Result<RequestDamagedStockToken_Response>.Failure("Product variant not found.");

        var reason = request.Reason.Trim();

        var manager = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == tenantId, cancellationToken);
        if (manager is null)
            return Result<RequestDamagedStockToken_Response>.Failure("Manager not found.");
        if (manager.Role != UserRole.StoreManager
            && manager.Role != UserRole.BoutiqueOwner
            && manager.Role != UserRole.SuperAdmin)
            return Result<RequestDamagedStockToken_Response>.Failure(
                "This user cannot approve. Only managers and owners can.");

        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<RequestDamagedStockToken_Response>.Failure(
                $"Manager account is locked. Try again in {remaining} minute(s).");
        }
        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<RequestDamagedStockToken_Response>.Failure("Manager has not set a PIN.");

        if (!_passwordHasher.Verify(request.Pin, manager.PinHash))
        {
            manager.FailedLoginCount += 1;
            if (manager.FailedLoginCount >= MaxFailedAttempts)
            {
                manager.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                manager.FailedLoginCount = 0;
            }
            await _db.SaveChangesAsync(cancellationToken);
            return Result<RequestDamagedStockToken_Response>.Failure("Invalid PIN.");
        }
        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        var purpose = request.To == "Sellable"
            ? ApprovalPurpose.DamagedStockReinstatement
            : ApprovalPurpose.DamagedStockWriteOff;

        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId            = tenantId,
            CashierUserId       = _user.UserId,
            ManagerUserId       = manager.Id,
            Purpose             = purpose,
            ReferenceEntityType = null,
            ReferenceEntityId   = null,
            IssuedAt            = now,
            ExpiresAt           = now.AddSeconds(TokenLifetimeSeconds),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeDamagedStockHash(
                request.ProductVariantId, request.Quantity, request.From, request.To, reason),
        };
        _db.ApprovalTokens.Add(token);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<RequestDamagedStockToken_Response>.Success(new RequestDamagedStockToken_Response
        {
            ApprovalTokenId = token.Id,
            ManagerName     = manager.FullName,
            ExpiresAt       = token.ExpiresAt,
        });
    }
}
