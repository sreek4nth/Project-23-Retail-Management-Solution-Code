using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

// W1 NR-02: owner grants and revokes per-shop capabilities for staff; every change is audited.
// Users see their own resolved scope (for the shell's shop switcher).

// ---------- Grant ----------

public class GrantShopAccess_Command : IRequest<Result<ShopGrant_Response>>
{
    public Guid UserId { get; set; }
    public Guid ShopId { get; set; }
    public ShopCapability Capability { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

public class GrantShopAccess_Validator : AbstractValidator<GrantShopAccess_Command>
{
    public GrantShopAccess_Validator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.ShopId).NotEmpty();
        RuleFor(x => x.Capability).IsInEnum();
        RuleFor(x => x.ExpiresAt)
            .Must(e => e is null || e.Value.ToUniversalTime() > DateTime.UtcNow)
            .WithMessage("Expiry must be in the future.");
    }
}

public class GrantShopAccess_Handler : IRequestHandler<GrantShopAccess_Command, Result<ShopGrant_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public GrantShopAccess_Handler(IAppDbContext context, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _context = context;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<ShopGrant_Response>> Handle(GrantShopAccess_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var target = await _context.Users.AsNoTracking()
            .Where(u => u.Id == request.UserId && u.TenantId == tenantId && u.IsActive)
            .Select(u => new { u.Id, u.Role })
            .FirstOrDefaultAsync(cancellationToken);
        if (target is null)
            return Result<ShopGrant_Response>.Failure("User not found or inactive.", "NOT_FOUND");
        if (ShopScopeService.IsGroupWideRole(target.Role.ToString()))
            return Result<ShopGrant_Response>.Failure("Owners and super admins already have access to all shops.", "GROUP_WIDE_ROLE");

        var shop = await _context.Shops.AsNoTracking()
            .Where(s => s.Id == request.ShopId && s.TenantId == tenantId && s.IsActive)
            .Select(s => new { s.Id, s.Code })
            .FirstOrDefaultAsync(cancellationToken);
        if (shop is null)
            return Result<ShopGrant_Response>.Failure("Shop not found or inactive.", "NOT_FOUND");

        var now = DateTime.UtcNow;
        var duplicate = await _context.UserShopGrants.AnyAsync(g =>
            g.TenantId == tenantId && g.UserId == request.UserId && g.ShopId == request.ShopId
            && g.Capability == request.Capability
            && g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now), cancellationToken);
        if (duplicate)
            return Result<ShopGrant_Response>.Failure("This user already has this capability for this shop.", "DUPLICATE");

        var grant = new UserShopGrant
        {
            TenantId = tenantId,
            UserId = request.UserId,
            ShopId = request.ShopId,
            Capability = request.Capability,
            GrantedByUserId = _user.UserId,
            ExpiresAt = request.ExpiresAt?.ToUniversalTime(),
        };
        _context.UserShopGrants.Add(grant);
        _audit.LogInTransaction(AuditAction.ShopAccessGranted, nameof(UserShopGrant),
            $"Granted {grant.Capability} on shop {shop.Code} to user {grant.UserId}" +
            (grant.ExpiresAt is null ? "" : $" until {grant.ExpiresAt:O}"), grant.Id);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<ShopGrant_Response>.Success(ShopGrant_Response.From(grant, now));
    }
}

// ---------- Revoke ----------

public class RevokeShopAccess_Command : IRequest<Result<ShopGrant_Response>>
{
    public Guid GrantId { get; set; }
}

public class RevokeShopAccess_Handler : IRequestHandler<RevokeShopAccess_Command, Result<ShopGrant_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService _audit;

    public RevokeShopAccess_Handler(IAppDbContext context, ITenantContext tenant, ICurrentUserContext user, IAuditLogService audit)
    {
        _context = context;
        _tenant = tenant;
        _user = user;
        _audit = audit;
    }

    public async Task<Result<ShopGrant_Response>> Handle(RevokeShopAccess_Command request, CancellationToken cancellationToken)
    {
        var grant = await _context.UserShopGrants
            .FirstOrDefaultAsync(g => g.Id == request.GrantId && g.TenantId == _tenant.TenantId, cancellationToken);
        if (grant is null)
            return Result<ShopGrant_Response>.Failure("Grant not found.", "NOT_FOUND");
        if (grant.RevokedAt is not null)
            return Result<ShopGrant_Response>.Failure("Grant is already revoked.", "ALREADY_REVOKED");

        var now = DateTime.UtcNow;
        grant.RevokedAt = now;
        grant.RevokedByUserId = _user.UserId;
        _audit.LogInTransaction(AuditAction.ShopAccessRevoked, nameof(UserShopGrant),
            $"Revoked {grant.Capability} on shop {grant.ShopId} from user {grant.UserId}", grant.Id);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<ShopGrant_Response>.Success(ShopGrant_Response.From(grant, now));
    }
}

// ---------- List grants (owner view) ----------

public class ListShopGrants_Query : IRequest<Result<List<ShopGrant_Response>>>
{
    public Guid? UserId { get; set; }
    public Guid? ShopId { get; set; }
    public bool IncludeInactive { get; set; }
}

public class ListShopGrants_Handler : IRequestHandler<ListShopGrants_Query, Result<List<ShopGrant_Response>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public ListShopGrants_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<List<ShopGrant_Response>>> Handle(ListShopGrants_Query request, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var query = _context.UserShopGrants.AsNoTracking().Where(g => g.TenantId == _tenant.TenantId);
        if (request.UserId is { } userId) query = query.Where(g => g.UserId == userId);
        if (request.ShopId is { } shopId) query = query.Where(g => g.ShopId == shopId);
        if (!request.IncludeInactive)
            query = query.Where(g => g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now));

        var grants = await query.OrderBy(g => g.UserId).ThenBy(g => g.ShopId).ThenBy(g => g.Capability)
            .ToListAsync(cancellationToken);
        return Result<List<ShopGrant_Response>>.Success(grants.Select(g => ShopGrant_Response.From(g, now)).ToList());
    }
}

// ---------- My scope (current user) ----------

public class GetMyShopScope_Query : IRequest<Result<MyShopScope_Response>> { }

public class MyShopScope_Response
{
    public bool AllShops { get; set; }
    public List<MyShop> Shops { get; set; } = new();
}

public class MyShop
{
    public Guid ShopId { get; set; }
    public Guid LegalEntityId { get; set; }
    public string LegalEntityName { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<ShopCapability> Capabilities { get; set; } = new();
    // W2 slice 2a: active counters, so a cashier can open a shift at one.
    public List<MyCounter> Counters { get; set; } = new();
}

public class MyCounter
{
    public Guid CounterId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public class GetMyShopScope_Handler : IRequestHandler<GetMyShopScope_Query, Result<MyShopScope_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IShopScopeService _scope;

    public GetMyShopScope_Handler(IAppDbContext context, ITenantContext tenant, ICurrentUserContext user, IShopScopeService scope)
    {
        _context = context;
        _tenant = tenant;
        _user = user;
        _scope = scope;
    }

    public async Task<Result<MyShopScope_Response>> Handle(GetMyShopScope_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var view = await _scope.GetScopeAsync(ShopCapability.View, cancellationToken);

        var shops = await _context.Shops.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.IsActive)
            .OrderBy(s => s.Code)
            .ToListAsync(cancellationToken);
        shops = shops.Where(s => view.Includes(s.Id)).ToList();

                var entityNames = await _context.LegalEntities.AsNoTracking()
            .Where(e => e.TenantId == tenantId)
            .ToDictionaryAsync(e => e.Id, e => e.Name, cancellationToken);

        var visibleShopIds = shops.Select(s => s.Id).ToList();
        var counters = await _context.Counters.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IsActive && visibleShopIds.Contains(c.ShopId))
            .OrderBy(c => c.Code)
            .ToListAsync(cancellationToken);

        Dictionary<Guid, List<ShopCapability>> caps;
        if (view.AllShops)
        {
            var all = Enum.GetValues<ShopCapability>().ToList();
            caps = shops.ToDictionary(s => s.Id, _ => all);
        }
        else
        {
            var now = DateTime.UtcNow;
            var userId = _user.UserId;
            var grants = await _context.UserShopGrants.AsNoTracking()
                .Where(g => g.TenantId == tenantId && g.UserId == userId
                            && g.RevokedAt == null && (g.ExpiresAt == null || g.ExpiresAt > now))
                .Select(g => new { g.ShopId, g.Capability })
                .ToListAsync(cancellationToken);
            caps = grants.GroupBy(g => g.ShopId).ToDictionary(
                grp => grp.Key,
                grp => grp.Select(g => g.Capability).Append(ShopCapability.View).Distinct().OrderBy(c => c).ToList());
        }

        return Result<MyShopScope_Response>.Success(new MyShopScope_Response
        {
            AllShops = view.AllShops,
            Shops = shops.Select(s => new MyShop
            {
                ShopId = s.Id, LegalEntityId = s.LegalEntityId, Code = s.Code, Name = s.Name,
                 LegalEntityName = entityNames.GetValueOrDefault(s.LegalEntityId, string.Empty),
                Capabilities = caps.TryGetValue(s.Id, out var c) ? c : new List<ShopCapability>(),
                Counters = counters.Where(k => k.ShopId == s.Id)
                    .Select(k => new MyCounter { CounterId = k.Id, Code = k.Code, Name = k.Name }).ToList(),
            }).ToList(),
        });
    }
}

// ---------- Shared response ----------

public class ShopGrant_Response
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid ShopId { get; set; }
    public ShopCapability Capability { get; set; }
    public Guid GrantedByUserId { get; set; }
    public DateTime GrantedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public bool IsActive { get; set; }

    public static ShopGrant_Response From(UserShopGrant g, DateTime utcNow) => new()
    {
        Id = g.Id, UserId = g.UserId, ShopId = g.ShopId, Capability = g.Capability,
        GrantedByUserId = g.GrantedByUserId, GrantedAt = g.CreatedAt, ExpiresAt = g.ExpiresAt,
        RevokedAt = g.RevokedAt, IsActive = g.IsActiveAt(utcNow),
    };
}