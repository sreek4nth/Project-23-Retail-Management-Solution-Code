using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Tenants.SelfProvision;

public class Tenant_SelfProvision_Handler
    : IRequestHandler<Tenant_SelfProvision_Command, Result<Tenant_SelfProvision_Response>>
{
    private readonly IAppDbContext _context;
    private readonly IJwtService _jwtService;
    private readonly IPasswordHasher _passwordHasher;

    public Tenant_SelfProvision_Handler(
        IAppDbContext context,
        IJwtService jwtService,
        IPasswordHasher passwordHasher)
    {
        _context = context;
        _jwtService = jwtService;
        _passwordHasher = passwordHasher;
    }

    public async Task<Result<Tenant_SelfProvision_Response>> Handle(
        Tenant_SelfProvision_Command request,
        CancellationToken cancellationToken)
    {
        var normalizedSlug = request.TenantSlug.Trim().ToLowerInvariant();

        // Slug must be globally unique across all tenants (not just within a tenant,
        // since it's the lookup key TenantResolverMiddleware uses before any tenant
        // is resolved).
        var slugTaken = await _context.Tenants
            .AnyAsync(t => t.Slug == normalizedSlug, cancellationToken);

        if (slugTaken)
            return Result<Tenant_SelfProvision_Response>.Failure(
                "That business slug is already taken. Please choose another.");

        // Email uniqueness only needs to be checked within the new tenant, but since
        // the tenant doesn't exist yet, any email is fine here by definition — no
        // check needed against other tenants' users.

        var tenant = new Tenant
        {
            Name = request.BusinessName.Trim(),
            Slug = normalizedSlug,
            IsActive = true
        };

        _context.Tenants.Add(tenant);

        var owner = new User
        {
            TenantId = tenant.Id,
            Email = request.Email.Trim(),
            FullName = request.FullName.Trim(),
            PasswordHash = _passwordHasher.Hash(request.Password),
            Role = UserRole.BoutiqueOwner,
            IsActive = true
        };

        _context.Users.Add(owner);

        // Tenant and its first user are saved together. If this fails partway,
        // EF Core's change tracking means neither row is committed — no orphaned
        // tenant-with-no-owner state is possible.
        await _context.SaveChangesAsync(cancellationToken);

        var token = _jwtService.GenerateToken(owner.Id, owner.Email, owner.Role.ToString(), tenant.Id);

        return Result<Tenant_SelfProvision_Response>.Success(new Tenant_SelfProvision_Response
        {
            TenantId = tenant.Id,
            TenantSlug = tenant.Slug,
            UserId = owner.Id,
            Email = owner.Email,
            Token = token,
            Role = owner.Role.ToString()
        });
    }
}