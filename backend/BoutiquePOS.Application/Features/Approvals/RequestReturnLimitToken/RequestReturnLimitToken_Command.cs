using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Application.Features.Returns.Common;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Approvals.RequestReturnLimitToken;

/// <summary>
/// C4 P0-5: a manager authorises, with their PIN, a cashier return whose server-computed
/// refund total exceeds ShopConfiguration.CashierReturnApprovalLimit. The token is
/// 60-second, single-use, bound to the requesting cashier and hashed over the sale,
/// consolidated lines, quantities and the server-computed total (never a client total).
/// Mirrors RequestShiftReopenToken (PIN check, lockout, manager roles).
/// </summary>
public class RequestReturnLimitToken_Command : IRequest<Result<RequestReturnLimitToken_Response>>
{
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin { get; set; } = string.Empty;
    public Guid OriginalSaleId { get; set; }
    public List<ReturnItemInput> Items { get; set; } = new();
}

public class RequestReturnLimitToken_Response
{
    public Guid ApprovalTokenId { get; set; }
    public string ManagerName { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public decimal ApprovedRefundTotal { get; set; }
}

public class RequestReturnLimitToken_Validator : AbstractValidator<RequestReturnLimitToken_Command>
{
    public RequestReturnLimitToken_Validator()
    {
        RuleFor(x => x.ManagerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.Pin).NotEmpty().Matches(@"^\d{4,6}$");
        RuleFor(x => x.OriginalSaleId).NotEmpty();
        RuleFor(x => x.Items).NotEmpty();
        RuleForEach(x => x.Items).ChildRules(i =>
        {
            i.RuleFor(x => x.SaleItemId).NotEmpty();
            i.RuleFor(x => x.ReturnQuantity).GreaterThan(0);
        });
    }
}

public class RequestReturnLimitToken_Handler
    : IRequestHandler<RequestReturnLimitToken_Command, Result<RequestReturnLimitToken_Response>>
{
    private const int TokenLifetimeSeconds = 60;
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher _passwordHasher;

    public RequestReturnLimitToken_Handler(
        IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IPasswordHasher passwordHasher)
    {
        _db = db; _tenant = tenant; _user = user; _passwordHasher = passwordHasher;
    }

    public async Task<Result<RequestReturnLimitToken_Response>> Handle(
        RequestReturnLimitToken_Command request, CancellationToken cancellationToken)
    {
        var tenantId  = _tenant.TenantId;
        var cashierId = _user.UserId;

        var sale = await _db.Sales
            .AsNoTracking()
            .Include(s => s.Items).ThenInclude(i => i.ProductVariant)
            .FirstOrDefaultAsync(s => s.Id == request.OriginalSaleId && s.TenantId == tenantId,
                                 cancellationToken);
        if (sale is null)
            return Result<RequestReturnLimitToken_Response>.Failure("Sale not found or does not belong to this store.");

        var quoteResult = await ReturnQuoteBuilder.BuildAsync(
            _db, tenantId, sale, request.Items, cancellationToken);
        if (!quoteResult.IsSuccess)
            return Result<RequestReturnLimitToken_Response>.Failure(quoteResult.Error!);
        var quote = quoteResult.Data!;

        var manager = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == tenantId, cancellationToken);
        if (manager is null)
            return Result<RequestReturnLimitToken_Response>.Failure("Manager not found.");

        if (manager.Role != UserRole.StoreManager
            && manager.Role != UserRole.BoutiqueOwner
            && manager.Role != UserRole.SuperAdmin)
            return Result<RequestReturnLimitToken_Response>.Failure(
                "This user cannot approve. Only managers and owners can.");

        if (manager.Id == cashierId)
            return Result<RequestReturnLimitToken_Response>.Failure(
                "A manager processing the return does not need an approval token.");

        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<RequestReturnLimitToken_Response>.Failure(
                $"Manager account is locked. Try again in {remaining} minute(s).");
        }

        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<RequestReturnLimitToken_Response>.Failure("Manager has not set a PIN.");

        if (!_passwordHasher.Verify(request.Pin, manager.PinHash))
        {
            manager.FailedLoginCount += 1;
            if (manager.FailedLoginCount >= MaxFailedAttempts)
            {
                manager.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                manager.FailedLoginCount = 0;
            }
            await _db.SaveChangesAsync(cancellationToken);
            return Result<RequestReturnLimitToken_Response>.Failure("Invalid PIN.");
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
            Purpose             = ApprovalPurpose.ReturnLimitException,
            // No ReferenceEntity at issuance: approval_tokens allows only one UNCONSUMED
            // token per (ReferenceEntityType, ReferenceEntityId), and an expired token is
            // never consumed - binding to the sale here would block every later approval
            // for that sale (e.g. a retry after the 60 s expiry). The sale, lines and total
            // are bound by ApprovedPayloadHash; ProcessReturn links the token to the
            // SaleReturn when it consumes it.
            ReferenceEntityType = null,
            ReferenceEntityId   = null,
            IssuedAt            = now,
            ExpiresAt           = now.AddSeconds(TokenLifetimeSeconds),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeReturnLimitHash(
                sale.Id,
                quote.Lines.Select(l => (l.SaleItemId, l.ReturnQuantity)),
                quote.TotalRefundable),
        };
        _db.ApprovalTokens.Add(token);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<RequestReturnLimitToken_Response>.Success(new RequestReturnLimitToken_Response
        {
            ApprovalTokenId     = token.Id,
            ManagerName         = manager.FullName,
            ExpiresAt           = token.ExpiresAt,
            ApprovedRefundTotal = quote.TotalRefundable,
        });
    }
}
