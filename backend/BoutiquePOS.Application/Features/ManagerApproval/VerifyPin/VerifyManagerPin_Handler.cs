// C3 DEC-06: cashier-side PIN verification.
// Cashier calls this with { managerEmail, pin } when a sale needs approval
// (e.g. >10% discount). On success, returns a single-use, 60-second approval
// token bound to the CALLING cashier. CompleteSale_Handler consumes the token.
//
// C2 lockout is reused: a wrong PIN increments FailedLoginCount on the manager
// and locks the manager account after 5 failures. The cashier's own lockout
// state is separate (they don't verify their own PIN here).

using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ManagerApproval.VerifyPin;

public class VerifyManagerPin_Command : IRequest<Result<VerifyManagerPin_Response>>
{
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin { get; set; } = string.Empty;

    // C3 Item 2b: financial payload the manager is approving. Used to bind
    // the token to the exact cart the cashier showed the manager.
    public List<VerifyManagerPin_CartLineInput> Items { get; set; } = new();
    public DiscountType? InvoiceDiscountType { get; set; }
    public decimal? InvoiceDiscountValue { get; set; }
    public decimal AcknowledgedGrandTotal { get; set; }
}

public class VerifyManagerPin_CartLineInput
{
    public Guid ProductVariantId { get; set; }
    public decimal Quantity { get; set; }
    public DiscountType? LineDiscountType { get; set; }
    public decimal? LineDiscountValue { get; set; }

    // C4 P0-5: manager-approved manual selling price for this line, if any.
    public decimal? OverrideUnitPrice { get; set; }
}

public class VerifyManagerPin_Response
{
    public Guid ApprovalTokenId { get; set; }
    public string ManagerName { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

public class VerifyManagerPin_Validator : AbstractValidator<VerifyManagerPin_Command>
{
    public VerifyManagerPin_Validator()
    {
        RuleFor(x => x.ManagerEmail)
            .NotEmpty().WithMessage("Manager email is required.")
            .EmailAddress().WithMessage("Manager email is not valid.");

        RuleFor(x => x.Pin)
            .NotEmpty().WithMessage("PIN is required.")
            .Matches(@"^\d{4,6}$").WithMessage("PIN must be 4 to 6 digits.");
    }
}

public class VerifyManagerPin_Handler : IRequestHandler<VerifyManagerPin_Command, Result<VerifyManagerPin_Response>>
{
    // Token lifetime - long enough for a cashier to fix a wrong discount and re-submit,
    // short enough that a leaked token has limited replay window.
    private const int TokenLifetimeSeconds = 60;

    // C2 lockout reuse - matches Auth_Login_Handler constants
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IPasswordHasher _passwordHasher;

    // C4 NEW-5: the approving manager must belong to the caller's shop. Users is
    // not tenant-filtered and emails are unique only per tenant, so the lookup is
    // scoped explicitly and the token is stamped with the caller's tenant.
    public VerifyManagerPin_Handler(
        IAppDbContext context,
        ITenantContext tenant,
        ICurrentUserContext currentUserContext,
        IPasswordHasher passwordHasher)
    {
        _context = context;
        _tenant = tenant;
        _currentUserContext = currentUserContext;
        _passwordHasher = passwordHasher;
    }

    public async Task<Result<VerifyManagerPin_Response>> Handle(
        VerifyManagerPin_Command request,
        CancellationToken cancellationToken)
    {
        var cashierId = _currentUserContext.UserId;

        // The tenant filter on IAppDbContext.Users ensures we only see managers
        // in the calling cashier's tenant.
        var manager = await _context.Users
            .FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == _tenant.TenantId,
                                 cancellationToken);

        if (manager is null)
            return Result<VerifyManagerPin_Response>.Failure("Manager not found.");

        // Only managers and above can approve.
        if (manager.Role != UserRole.StoreManager
            && manager.Role != UserRole.BoutiqueOwner
            && manager.Role != UserRole.SuperAdmin)
        {
            return Result<VerifyManagerPin_Response>.Failure(
                "This user cannot approve sales. Only managers and owners can.");
        }

        // C2 lockout check BEFORE password verify (same order as Auth_Login_Handler)
        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            return Result<VerifyManagerPin_Response>.Failure(
                $"Manager account is locked. Try again in {remaining} minute(s).");
        }

        if (string.IsNullOrWhiteSpace(manager.PinHash))
            return Result<VerifyManagerPin_Response>.Failure(
                "Manager has not set a PIN. Ask them to set one via the PIN settings.");

        if (!_passwordHasher.Verify(request.Pin, manager.PinHash))
        {
            // Reuse C2 lockout logic
            manager.FailedLoginCount += 1;
            if (manager.FailedLoginCount >= MaxFailedAttempts)
            {
                manager.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                manager.FailedLoginCount = 0;
            }
            await _context.SaveChangesAsync(cancellationToken);
            return Result<VerifyManagerPin_Response>.Failure("Invalid PIN.");
        }

        // Successful verify - reset the failed counter (mirror of login flow)
        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        // Issue the approval token
        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId = _tenant.TenantId,
            CashierUserId = cashierId,
            ManagerUserId = manager.Id,
            Purpose = ApprovalPurpose.SaleDiscount,
            ReferenceEntityType = "Sale",
            IssuedAt = now,
            ExpiresAt = now.AddSeconds(TokenLifetimeSeconds)
        };
        // C3 Item 2b: bind token to the exact financial payload the manager approved.
        token.ApprovedPayloadHash = ApprovalPayloadHasher.ComputeHash(ApprovalPurpose.SaleDiscount, 
            request.Items.Select(i => new ApprovalPayloadHasher.LineInput(
                i.ProductVariantId, i.Quantity, i.LineDiscountType, i.LineDiscountValue, i.OverrideUnitPrice)),
            request.InvoiceDiscountType,
            request.InvoiceDiscountValue,
            request.AcknowledgedGrandTotal);

        _context.ApprovalTokens.Add(token);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<VerifyManagerPin_Response>.Success(new VerifyManagerPin_Response
        {
            ApprovalTokenId = token.Id,
            ManagerName = manager.FullName,
            ExpiresAt = token.ExpiresAt
        });
    }
}
