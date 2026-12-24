using System.Security.Claims;
using BoutiquePOS.Application.Features.Organization;
using BoutiquePOS.Infrastructure.Identity;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Infrastructure.MultiTenancy;

public class TenantResolverMiddleware
{
    private readonly RequestDelegate _next;

    private static readonly PathString[] AnonymousAllowedPaths =
    {
        new PathString("/health"),
        new PathString("/api/auth/login"),
        new PathString("/api/tenants/signup"),
        new PathString("/swagger"),
        new PathString("/openapi"),
    };

    public TenantResolverMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, BoutiqueDbContext dbContext, TenantContext tenantContext)
    {
        // C2: Only enforce tenant resolution for API requests.
        // Static assets (js/css/html) and SPA routes (e.g. /login) must pass through
        // so that the production frontend can be served by the API itself.
        if (!context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            var claimValue = context.User.FindFirst("tenantId")?.Value;
            if (!Guid.TryParse(claimValue, out var tenantId) || tenantId == Guid.Empty)
            {
                await WriteProblemAsync(context, StatusCodes.Status403Forbidden,
                    "Authenticated token does not contain a valid tenantId claim.");
                return;
            }

            var tenant = await dbContext.Tenants
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive);

            if (tenant == null)
            {
                await WriteProblemAsync(context, StatusCodes.Status403Forbidden,
                    "Token tenant is not found or is inactive.");
                return;
            }

            var headerSlug = context.Request.Headers["X-Tenant-Slug"].FirstOrDefault();
            if (!string.IsNullOrEmpty(headerSlug) &&
                !string.Equals(tenant.Slug, headerSlug, StringComparison.OrdinalIgnoreCase))
            {
                await WriteProblemAsync(context, StatusCodes.Status403Forbidden,
                    "X-Tenant-Slug header does not match the authenticated token.");
                return;
            }

            tenantContext.SetTenant(tenant.Id, tenant.Slug);

            // W1 slice 8b: a support account's token works only while its support grant is open,
            // so the Owner stopping a grant (or the grant ending) shuts the access at once.
            if (context.User.FindFirst(JwtService.SupportClaim)?.Value == "true")
            {
                var userIdValue = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!Guid.TryParse(userIdValue, out var userId)
                    || !await SupportAccessRules.HasOpenGrantAsync(dbContext, tenant.Id, userId, DateTime.UtcNow, context.RequestAborted))
                {
                    await WriteProblemAsync(context, StatusCodes.Status401Unauthorized,
                        "Support access has ended. Ask the owner for new support access.");
                    return;
                }
            }

            // W6-0a (GAP-W6-002, cross-track F-48): a token works only while its user is still active, still has the
            // role in the token and the token is not older than the user's session version. Switching a user off,
            // giving another role or a new password raises the version (database trigger), so older tokens - also
            // after the user is switched on again - are refused at the next request. One indexed read per request.
            if (!await SessionIsCurrentAsync(context, dbContext, tenant.Id))
            {
                await WriteProblemAsync(context, StatusCodes.Status401Unauthorized,
                    "Your session has ended. Please sign in again.");
                return;
            }

            await _next(context);
            return;
        }

        if (IsAnonymousAllowed(context.Request.Path))
        {
            await _next(context);
            return;
        }

        await WriteProblemAsync(context, StatusCodes.Status401Unauthorized,
            "Authentication required.");
    }

    private static async Task<bool> SessionIsCurrentAsync(HttpContext context, BoutiqueDbContext dbContext, Guid tenantId)
    {
        if (!Guid.TryParse(context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
            return false;
        var tokenRole = context.User.FindFirst(ClaimTypes.Role)?.Value;
        // A token issued before W6-0a has no version: it counts as version 0.
        var versionText = context.User.FindFirst(JwtService.SessionVersionClaim)?.Value;
        var tokenVersion = 0;
        if (versionText is not null && !int.TryParse(versionText, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out tokenVersion))
            return false;

        var user = await dbContext.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == userId && u.TenantId == tenantId)
            .Select(u => new { u.IsActive, u.Role, u.SessionVersion })
            .FirstOrDefaultAsync(context.RequestAborted);
        return user is not null
               && user.IsActive
               && string.Equals(user.Role.ToString(), tokenRole, StringComparison.Ordinal)
               && user.SessionVersion == tokenVersion;
    }

    private static bool IsAnonymousAllowed(PathString path)
    {
        foreach (var allowed in AnonymousAllowedPaths)
        {
            if (path.StartsWithSegments(allowed, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static async Task WriteProblemAsync(HttpContext context, int statusCode, string message)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { error = message });
    }
}
