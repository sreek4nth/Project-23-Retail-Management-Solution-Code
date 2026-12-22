using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Billing;
using BoutiquePOS.Domain.Entities.Billing;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Approvals.RequestCreditLimitToken;

/// <summary>
/// W4 slice 7 (CTL-07, CTL-09; check W4-06): a second owner or manager approves, with their PIN, a credit sale
/// that would take the customer above the approved credit limit. Before W4 there was no way to get this approval
/// and the sale accepted any unexpired token of the purpose. The token is 60-second, single-use, for the requesting
/// user, and bound to the customer, the credit amount, the balance after the sale and the limit, all computed on
/// the server. The person who sells cannot approve their own sale. What the limits are is the customer's policy
/// (DEC-07); this only enforces the limits that are set.
/// </summary>
public class RequestCreditLimitToken_Command : IRequest<Result<RequestCreditLimitToken_Response>>
{
    public string ManagerEmail { get; set; } = string.Empty;
    public string Pin { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public decimal CreditAmount { get; set; }
}

public class RequestCreditLimitToken_Response
{
    public Guid ApprovalTokenId { get; set; }
    public string ManagerName { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public decimal CreditAmount { get; set; }
    public decimal BalanceAfterSale { get; set; }
    public decimal Limit { get; set; }
}

public class RequestCreditLimitToken_Validator : AbstractValidator<RequestCreditLimitToken_Command>
{
    public RequestCreditLimitToken_Validator()
    {
        RuleFor(x => x.ManagerEmail).NotEmpty().EmailAddress();
        RuleFor(x => x.Pin).NotEmpty().Matches(@"^\d{4,6}$");
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.CreditAmount).GreaterThan(0);
    }
}

public class RequestCreditLimitToken_Handler
    : IRequestHandler<RequestCreditLimitToken_Command, Result<RequestCreditLimitToken_Response>>
{
    private const int TokenLifetimeSeconds = 60;
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 15;

    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IPasswordHasher _passwordHasher;

    public RequestCreditLimitToken_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IPasswordHasher passwordHasher)
    {
        _db = db; _tenant = tenant; _user = user; _passwordHasher = passwordHasher;
    }

    public async Task<Result<RequestCreditLimitToken_Response>> Handle(RequestCreditLimitToken_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        static Result<RequestCreditLimitToken_Response> Fail(string m, string code) => Result<RequestCreditLimitToken_Response>.Failure(m, code);

        if (!RoleNames.IsManagerOrAbove(_user.Role))
            return Fail("Only an owner or manager makes credit sales.", "credit_sale_forbidden");
        var customerOk = await _db.Customers.AsNoTracking().AnyAsync(c => c.Id == request.CustomerId && c.TenantId == tenantId, ct);
        if (!customerOk) return Fail("Customer not found.", "customer_not_found");

        // The same figures CompleteSale uses.
        var limit = await _db.CreditLimitApprovals
            .Where(a => a.CustomerId == request.CustomerId && a.State == CreditLimitApprovalState.Approved)
            .OrderByDescending(a => a.ApprovedAt).Select(a => a.ApprovedAmount).FirstOrDefaultAsync(ct);
        if (!limit.HasValue || limit.Value <= 0m) return Fail("Customer does not have an approved credit limit.", "credit_limit_missing");
        var exposure = await _db.CustomerLedgers
            .Where(l => l.CustomerId == request.CustomerId && l.State == CustomerLedgerState.Posted)
            .SumAsync(l => (decimal?)l.AmountDelta, ct) ?? 0m;
        var credit = decimal.Round(request.CreditAmount, 2);
        var projected = exposure + credit;
        if (projected <= limit.Value) return Fail("This sale is within the credit limit; no approval is needed.", "credit_within_limit");

        var manager = await _db.Users.FirstOrDefaultAsync(u => u.Email == request.ManagerEmail && u.IsActive && u.TenantId == tenantId, ct);
        if (manager is null) return Fail("Manager not found.", "approver_invalid");
        if (manager.Role != UserRole.StoreManager && manager.Role != UserRole.BoutiqueOwner && manager.Role != UserRole.SuperAdmin)
            return Fail("This user cannot approve. Only managers and owners can.", "approver_invalid");
        if (manager.Id == _user.UserId)
            return Fail("Another owner or manager must approve; you cannot approve your own credit sale.", "approver_invalid");
        if (manager.LockedUntil.HasValue && manager.LockedUntil.Value > DateTime.UtcNow)
            return Fail($"Manager account is locked. Try again in {(int)Math.Ceiling((manager.LockedUntil.Value - DateTime.UtcNow).TotalMinutes)} minute(s).", "approver_locked");
        if (string.IsNullOrWhiteSpace(manager.PinHash)) return Fail("Manager has not set a PIN.", "approver_invalid");
        if (!_passwordHasher.Verify(request.Pin, manager.PinHash))
        {
            manager.FailedLoginCount += 1;
            if (manager.FailedLoginCount >= MaxFailedAttempts)
            {
                manager.LockedUntil = DateTime.UtcNow.AddMinutes(LockoutMinutes);
                manager.FailedLoginCount = 0;
            }
            await _db.SaveChangesAsync(ct);
            return Fail("Invalid PIN.", "approver_invalid");
        }
        if (manager.FailedLoginCount > 0 || manager.LockedUntil.HasValue)
        {
            manager.FailedLoginCount = 0;
            manager.LockedUntil = null;
        }

        var now = DateTime.UtcNow;
        var token = new ApprovalToken
        {
            TenantId = tenantId,
            CashierUserId = _user.UserId,
            ManagerUserId = manager.Id,
            Purpose = ApprovalPurpose.CreditLimitException,
            ReferenceEntityType = null,   // bound by the payload hash; see RequestReturnLimitToken for why
            ReferenceEntityId = null,
            IssuedAt = now,
            ExpiresAt = now.AddSeconds(TokenLifetimeSeconds),
            ApprovedPayloadHash = ApprovalPayloadHasher.ComputeCreditLimitExceptionHash(request.CustomerId, credit, projected, limit.Value),
        };
        _db.ApprovalTokens.Add(token);
        await _db.SaveChangesAsync(ct);

        return Result<RequestCreditLimitToken_Response>.Success(new RequestCreditLimitToken_Response
        {
            ApprovalTokenId = token.Id, ManagerName = manager.FullName, ExpiresAt = token.ExpiresAt,
            CreditAmount = credit, BalanceAfterSale = projected, Limit = limit.Value,
        });
    }
}
