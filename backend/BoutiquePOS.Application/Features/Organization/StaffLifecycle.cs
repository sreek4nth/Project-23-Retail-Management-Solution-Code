using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

// W6-C06 (W6 review; GAP-W6-006, DEC-12, F-48): the owner switches a manager's or cashier's login off and on again,
// and changes a login between manager and cashier, inside the app. It uses the existing users, roles and shop grants:
//   - only the two approved staff roles (StoreManager, Cashier); owners and super admins are not changed here;
//   - the owner cannot change their own login; a login of another group is "not found";
//   - switching off or changing the role raises the login's session version (database trigger, W6-0a), so every
//     token issued before is refused on its next request; switching on again does not revive those tokens - a new
//     sign-in is needed;
//   - shop grants, history and every business record stay as they are; nothing is deleted;
//   - each change is audited with the old and new value and the reason. Enforced on the server (owner policy).

public static class StaffErrors
{
    public const string NotFound = "NOT_FOUND";
    public const string NotStaff = "staff_not_changeable";
    public const string Self = "staff_self_change";
}

public class StaffAccount_Response
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public bool IsActive { get; set; }
    public int ActiveShopGrants { get; set; }
}

// ---- list -------------------------------------------------------------------------------------------------------

public class ListStaffAccounts_Query : IRequest<Result<List<StaffAccount_Response>>> { }

public class ListStaffAccounts_Handler : IRequestHandler<ListStaffAccounts_Query, Result<List<StaffAccount_Response>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public ListStaffAccounts_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<List<StaffAccount_Response>>> Handle(ListStaffAccounts_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var now = DateTime.UtcNow;
        var staff = await _db.Users.AsNoTracking()
            .Where(u => u.TenantId == tenantId && (u.Role == UserRole.StoreManager || u.Role == UserRole.Cashier))
            .OrderByDescending(u => u.IsActive).ThenBy(u => u.FullName).ThenBy(u => u.Email)
            .Select(u => new StaffAccount_Response
            {
                Id = u.Id, FullName = u.FullName, Email = u.Email, Role = u.Role, IsActive = u.IsActive,
                ActiveShopGrants = _db.UserShopGrants.Count(g => g.TenantId == tenantId && g.UserId == u.Id && g.RevokedAt == null
                                                                 && (g.ExpiresAt == null || g.ExpiresAt > now)),
            })
            .ToListAsync(ct);
        return Result<List<StaffAccount_Response>>.Success(staff);
    }
}

// ---- switch off / on ----------------------------------------------------------------------------------------------

public class SetStaffActive_Command : IRequest<Result<StaffAccount_Response>>
{
    public Guid UserId { get; set; }
    public bool IsActive { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class SetStaffActive_Validator : AbstractValidator<SetStaffActive_Command>
{
    public SetStaffActive_Validator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Give a reason (it is kept in the audit log).").MaximumLength(300);
    }
}

public class SetStaffActive_Handler : IRequestHandler<SetStaffActive_Command, Result<StaffAccount_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public SetStaffActive_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<StaffAccount_Response>> Handle(SetStaffActive_Command request, CancellationToken ct)
    {
        var (target, error, code) = await StaffRules.FindChangeableAsync(_db, _tenant.TenantId, _user.UserId, request.UserId, ct);
        if (target is null) return Result<StaffAccount_Response>.Failure(error!, code!);

        if (target.IsActive != request.IsActive)
        {
            _audit.LogInTransaction(AuditAction.StaffChanged, "User",
                $"Staff login {(request.IsActive ? "switched on" : "switched off")}: {target.FullName} ({target.Email}), role {target.Role}. " +
                $"Reason: {request.Reason.Trim()}. Earlier sign-ins of this login no longer work.", target.Id);
            target.IsActive = request.IsActive;   // the session version is raised by the database trigger
            target.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
        return Result<StaffAccount_Response>.Success(StaffRules.ToResponse(target));
    }
}

// ---- role -------------------------------------------------------------------------------------------------------

public class SetStaffRole_Command : IRequest<Result<StaffAccount_Response>>
{
    public Guid UserId { get; set; }
    public UserRole Role { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class SetStaffRole_Validator : AbstractValidator<SetStaffRole_Command>
{
    public SetStaffRole_Validator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Role).Must(r => r is UserRole.StoreManager or UserRole.Cashier)
            .WithMessage("A staff login can be a manager or a cashier.");
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Give a reason (it is kept in the audit log).").MaximumLength(300);
    }
}

public class SetStaffRole_Handler : IRequestHandler<SetStaffRole_Command, Result<StaffAccount_Response>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public SetStaffRole_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<StaffAccount_Response>> Handle(SetStaffRole_Command request, CancellationToken ct)
    {
        if (request.Role is not (UserRole.StoreManager or UserRole.Cashier))
            return Result<StaffAccount_Response>.Failure("A staff login can be a manager or a cashier.", StaffErrors.NotStaff);
        var (target, error, code) = await StaffRules.FindChangeableAsync(_db, _tenant.TenantId, _user.UserId, request.UserId, ct);
        if (target is null) return Result<StaffAccount_Response>.Failure(error!, code!);

        if (target.Role != request.Role)
        {
            _audit.LogInTransaction(AuditAction.StaffChanged, "User",
                $"Staff role changed: {target.FullName} ({target.Email}) {target.Role} -> {request.Role}. Reason: {request.Reason.Trim()}. " +
                "Earlier sign-ins of this login no longer work; shop grants are unchanged.", target.Id);
            target.Role = request.Role;           // the session version is raised by the database trigger
            target.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
        return Result<StaffAccount_Response>.Success(StaffRules.ToResponse(target));
    }
}

internal static class StaffRules
{
    public static async Task<(BoutiquePOS.Domain.Entities.User? User, string? Error, string? Code)> FindChangeableAsync(
        IAppDbContext db, Guid tenantId, Guid currentUserId, Guid userId, CancellationToken ct)
    {
        // Users are not tenant-filtered by EF, so the tenant is checked explicitly.
        var user = await db.Users.FirstOrDefaultAsync(u => u.TenantId == tenantId && u.Id == userId, ct);
        if (user is null) return (null, "Staff login not found.", StaffErrors.NotFound);
        if (user.Id == currentUserId) return (null, "You cannot change your own login here.", StaffErrors.Self);
        if (user.Role is not (UserRole.StoreManager or UserRole.Cashier))
            return (null, "Only manager and cashier logins can be changed here.", StaffErrors.NotStaff);
        return (user, null, null);
    }

    public static StaffAccount_Response ToResponse(BoutiquePOS.Domain.Entities.User u) => new()
    {
        Id = u.Id, FullName = u.FullName, Email = u.Email, Role = u.Role, IsActive = u.IsActive,
    };
}
