using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

// W1 slice 8b (ADM-20/OPS-21/OPS-22): time-limited support access.
// The Owner marks a staff account as a support account. It can then log in and use the API only
// while an Owner-given grant is open (reason + end time, at most 72 hours). The Owner can stop a
// grant at any time. Marking, granting, stopping and refused logins are written to the audit log.

public static class SupportAccessRules
{
    public const int MaxHours = 72;

    /// <summary>True when the support account has an open grant now (used by login and by every API call).</summary>
    public static Task<bool> HasOpenGrantAsync(IAppDbContext db, Guid tenantId, Guid userId, DateTime utcNow, CancellationToken ct) =>
        db.SupportAccessGrants.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(g => g.TenantId == tenantId && g.UserId == userId && g.RevokedAt == null
                           && g.StartsAt <= utcNow && g.EndsAt > utcNow, ct);
}

public class SupportAccountDto
{
    public Guid UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsSupportAccount { get; set; }
    public DateTime? OpenUntil { get; set; } // end of the open grant, if any
}

public class SupportGrantDto
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string GrantedByName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty; // Open, Ended, Stopped
}

public class SupportAccessDto
{
    public List<SupportAccountDto> Accounts { get; set; } = new();
    public List<SupportGrantDto> Grants { get; set; } = new(); // newest 50
}

internal static class SupportAudit
{
    public static void Write(IAppDbContext db, Guid tenantId, ICurrentUserContext user, AuditAction action, Guid entityId, string description) =>
        db.AuditLogs.Add(new BoutiquePOS.Domain.Entities.Audit.AuditLog
        {
            TenantId = tenantId, UserId = user.UserId, UserRole = user.Role, Action = action,
            EntityType = "User", EntityId = entityId, Description = description, OccurredAt = DateTime.UtcNow,
        });
}

// -- Read --------------------------------------------------------------------------
public class SupportAccess_Get_Query : IRequest<Result<SupportAccessDto>> { }

public class SupportAccess_Get_Handler : IRequestHandler<SupportAccess_Get_Query, Result<SupportAccessDto>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public SupportAccess_Get_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<SupportAccessDto>> Handle(SupportAccess_Get_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var now = DateTime.UtcNow;
        var users = await _db.Users.AsNoTracking().Where(u => u.TenantId == tenantId).OrderBy(u => u.FullName).ToListAsync(ct);
        var grants = await _db.SupportAccessGrants.AsNoTracking().Where(g => g.TenantId == tenantId)
            .OrderByDescending(g => g.StartsAt).Take(50).ToListAsync(ct);
        var names = users.ToDictionary(u => u.Id, u => u.FullName);

        return Result<SupportAccessDto>.Success(new SupportAccessDto
        {
            Accounts = users.Select(u => new SupportAccountDto
            {
                UserId = u.Id, FullName = u.FullName, Email = u.Email, Role = u.Role.ToString(), IsActive = u.IsActive,
                IsSupportAccount = u.IsSupportAccount,
                OpenUntil = grants.Where(g => g.UserId == u.Id && g.IsOpenAt(now)).Select(g => (DateTime?)g.EndsAt).Max(),
            }).ToList(),
            Grants = grants.Select(g => new SupportGrantDto
            {
                Id = g.Id, UserId = g.UserId, UserName = names.GetValueOrDefault(g.UserId, "?"), Reason = g.Reason,
                StartsAt = g.StartsAt, EndsAt = g.EndsAt, RevokedAt = g.RevokedAt,
                GrantedByName = names.GetValueOrDefault(g.GrantedByUserId, "?"),
                Status = g.RevokedAt != null ? "Stopped" : g.IsOpenAt(now) ? "Open" : "Ended",
            }).ToList(),
        });
    }
}

// -- Mark / unmark a support account --------------------------------------------------
public class SupportAccount_Set_Command : IRequest<Result<bool>>
{
    public Guid UserId { get; set; }
    public bool IsSupportAccount { get; set; }
}

public class SupportAccount_Set_Handler : IRequestHandler<SupportAccount_Set_Command, Result<bool>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public SupportAccount_Set_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<bool>> Handle(SupportAccount_Set_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var target = await _db.Users.FirstOrDefaultAsync(u => u.Id == request.UserId && u.TenantId == tenantId, ct);
        if (target is null)
            return Result<bool>.Failure("Staff account not found.", "NOT_FOUND");
        if (target.Id == _user.UserId)
            return Result<bool>.Failure("You cannot change your own account.", "SELF");
        if (target.Role is UserRole.BoutiqueOwner or UserRole.SuperAdmin)
            return Result<bool>.Failure("An owner account cannot be a support account.", "OWNER_ACCOUNT");
        if (target.IsSupportAccount == request.IsSupportAccount)
            return Result<bool>.Success(true);

        target.IsSupportAccount = request.IsSupportAccount;
        target.UpdatedAt = DateTime.UtcNow;
        SupportAudit.Write(_db, tenantId, _user, AuditAction.SupportAccountChanged, target.Id,
            request.IsSupportAccount
                ? $"{target.Email} marked as a support account: it can log in only during an open support grant."
                : $"{target.Email} is no longer a support account.");
        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }
}

// -- Open a grant ---------------------------------------------------------------------------
public class SupportGrant_Open_Command : IRequest<Result<SupportGrantDto>>
{
    public Guid UserId { get; set; }
    public int Hours { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class SupportGrant_Open_Validator : AbstractValidator<SupportGrant_Open_Command>
{
    public SupportGrant_Open_Validator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Hours).InclusiveBetween(1, SupportAccessRules.MaxHours)
            .WithMessage($"Support access can be given for 1 to {SupportAccessRules.MaxHours} hours.");
        RuleFor(x => x.Reason).Must(r => !string.IsNullOrWhiteSpace(r) && r.Trim().Length >= 5)
            .WithMessage("Give a reason (at least 5 characters).")
            .MaximumLength(300).WithMessage("The reason must not exceed 300 characters.");
    }
}

public class SupportGrant_Open_Handler : IRequestHandler<SupportGrant_Open_Command, Result<SupportGrantDto>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public SupportGrant_Open_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<SupportGrantDto>> Handle(SupportGrant_Open_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var now = DateTime.UtcNow;
        // The handler checks the limits again (the validator runs only through the API).
        if (request.Hours < 1 || request.Hours > SupportAccessRules.MaxHours || string.IsNullOrWhiteSpace(request.Reason))
            return Result<SupportGrantDto>.Failure("Give a reason and 1 to 72 hours.", "INVALID");

        var target = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == request.UserId && u.TenantId == tenantId, ct);
        if (target is null)
            return Result<SupportGrantDto>.Failure("Staff account not found.", "NOT_FOUND");
        if (!target.IsSupportAccount)
            return Result<SupportGrantDto>.Failure("Only a support account can be given support access.", "NOT_SUPPORT_ACCOUNT");
        if (!target.IsActive)
            return Result<SupportGrantDto>.Failure("This account is inactive.", "INACTIVE");
        if (await SupportAccessRules.HasOpenGrantAsync(_db, tenantId, target.Id, now, ct))
            return Result<SupportGrantDto>.Failure("This account already has open support access. Stop it first to change it.", "ALREADY_OPEN");

        var grant = new SupportAccessGrant
        {
            TenantId = tenantId, UserId = target.Id, GrantedByUserId = _user.UserId, Reason = request.Reason.Trim(),
            StartsAt = now, EndsAt = now.AddHours(request.Hours),
        };
        _db.SupportAccessGrants.Add(grant);
        SupportAudit.Write(_db, tenantId, _user, AuditAction.SupportAccessGranted, target.Id,
            $"Support access for {target.Email} opened for {request.Hours} hour(s), until {grant.EndsAt:yyyy-MM-dd HH:mm} UTC. Reason: {grant.Reason}");
        await _db.SaveChangesAsync(ct);

        return Result<SupportGrantDto>.Success(new SupportGrantDto
        {
            Id = grant.Id, UserId = target.Id, UserName = target.FullName, Reason = grant.Reason,
            StartsAt = grant.StartsAt, EndsAt = grant.EndsAt, Status = "Open",
        });
    }
}

// -- Stop a grant ---------------------------------------------------------------------------
public class SupportGrant_Stop_Command : IRequest<Result<bool>>
{
    public Guid GrantId { get; set; }
}

public class SupportGrant_Stop_Handler : IRequestHandler<SupportGrant_Stop_Command, Result<bool>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public SupportGrant_Stop_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<bool>> Handle(SupportGrant_Stop_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var now = DateTime.UtcNow;
        var grant = await _db.SupportAccessGrants.FirstOrDefaultAsync(g => g.Id == request.GrantId && g.TenantId == tenantId, ct);
        if (grant is null)
            return Result<bool>.Failure("Support access not found.", "NOT_FOUND");
        if (!grant.IsOpenAt(now))
            return Result<bool>.Failure("This support access is not open.", "NOT_OPEN");

        grant.RevokedAt = now;
        grant.RevokedByUserId = _user.UserId;
        grant.UpdatedAt = now;
        var email = await _db.Users.Where(u => u.Id == grant.UserId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        SupportAudit.Write(_db, tenantId, _user, AuditAction.SupportAccessRevoked, grant.UserId,
            $"Support access for {email} stopped by the owner (it was open until {grant.EndsAt:yyyy-MM-dd HH:mm} UTC).");
        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }
}
