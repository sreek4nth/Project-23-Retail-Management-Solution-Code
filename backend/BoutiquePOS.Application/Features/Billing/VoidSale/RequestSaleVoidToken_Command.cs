using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Billing.VoidSale;

/// <summary>
/// C4 P0-5 (DEC-06 #7): a manager authorises a void with their email + PIN. The
/// 60-second single-use token (Purpose = Void) is bound to the sale, its grand
/// total and the stated reason. Always required, whatever the caller's role: a
/// manager or owner voiding their own sale re-authenticates with their own PIN
/// (DEC-06 #5). No ReferenceEntity at issuance (see RequestReturnLimitToken: an
/// expired, never-consumed token must not block a retry); VoidSale links it.
/// </summary>
public class RequestSaleVoidToken_Command : IRequest<Result<RequestSaleVoidToken_Response>>
{
    public Guid   SaleId       { get; set; }
    public string Reason       { get; set; } = string.Empty;
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin          { get; set; } = string.Empty;
}

public class RequestSaleVoidToken_Response
{
    public Guid     ApprovalTokenId { get; set; }
    public string   ManagerName     { get; set; } = string.Empty;
    public DateTime ExpiresAt       { get; set; }
    public decimal  GrandTotal      { get; set; }
}

public class RequestSaleVoidToken_Validator : AbstractValidator<RequestSaleVoidToken_Command>
{
    public RequestSaleVoidToken_Validator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("A reason is required to void a sale.").MaximumLength(500);
        RuleFor(x => x.ManagerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.Pin).NotEmpty().Matches(@"^\d{4,6}$");
    }
}

public class RequestSaleVoidToken_Handler
    : IRequestHandler<RequestSaleVoidToken_Command, Result<RequestSaleVoidToken_Response>>
{
    private const int TokenLifetimeSeconds = 60;
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher _passwordHasher;

    public RequestSaleVoidToken_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IPasswordHasher passwordHasher)
    {
        _db = db; _tenant = tenant; _user = user; _passwordHasher = passwordHasher;
    }

    public async Task<Result<RequestSaleVoidToken_Response>> Handle(
        RequestSaleVoidToken_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
            return Result<RequestSaleVoidToken_Response>.Failure("A reason is required to void a sale.");

        var sale = await _db.Sales.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == request.SaleId && s.TenantId == tenantId, cancellationToken);
        if (sale is null)
            return Result<RequestSaleVoidToken_Response>.Failure("Sale not found.", SaleVoidRules.NotFound);

        var eligible = await SaleVoidRules.CheckAsync(_db, tenantId, sale, cancellationToken);
        if (!eligible.IsSuccess)
            return Result<RequestSaleVoidToken_Response>.Failure(eligible.Error!, eligible.Code!);

        var manager = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == tenantId, cancellationToken);
        if (manager is null)
            return Result<RequestSaleVoidToken_Response>.Failure("Manager not found.");
        if (manager.Role != UserRole.StoreManager
            && manager.Role != UserRole.BoutiqueOwner
            && manager.Role != UserRole.SuperAdmin)
            return Result<RequestSaleVoidToken_Response>.Failure(
                "This user cannot approve. Only managers and owners can.");

        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<RequestSaleVoidToken_Response>.Failure(
                $"Manager account is locked. Try again in {remaining} minute(s).");
        }
        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<RequestSaleVoidToken_Response>.Failure("Manager has not set a PIN.");

        if (!_passwordHasher.Verify(request.Pin, manager.PinHash))
        {
            manager.FailedLoginCount += 1;
            if (manager.FailedLoginCount >= MaxFailedAttempts)
            {
                manager.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                manager.FailedLoginCount = 0;
            }
            await _db.SaveChangesAsync(cancellationToken);
            return Result<RequestSaleVoidToken_Response>.Failure("Invalid PIN.");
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
            CashierUserId       = _user.UserId,
            ManagerUserId       = manager.Id,
            Purpose             = ApprovalPurpose.Void,
            ReferenceEntityType = null,
            ReferenceEntityId   = null,
            IssuedAt            = now,
            ExpiresAt           = now.AddSeconds(TokenLifetimeSeconds),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeSaleVoidHash(sale.Id, sale.GrandTotal, reason),
        };
        _db.ApprovalTokens.Add(token);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<RequestSaleVoidToken_Response>.Success(new RequestSaleVoidToken_Response
        {
            ApprovalTokenId = token.Id,
            ManagerName     = manager.FullName,
            ExpiresAt       = token.ExpiresAt,
            GrandTotal      = sale.GrandTotal,
        });
    }
}
