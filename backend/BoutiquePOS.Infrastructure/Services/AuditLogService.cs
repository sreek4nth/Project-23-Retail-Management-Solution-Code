using BoutiquePOS.Domain.Entities.Audit;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;

namespace BoutiquePOS.Infrastructure.Services;

public class AuditLogService : IAuditLogService
{
    private readonly BoutiqueDbContext    _db;
    private readonly ITenantContext       _tenant;
    private readonly ICurrentUserContext  _user;
    private readonly IHttpContextAccessor _http;

    public AuditLogService(
        BoutiqueDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IHttpContextAccessor http)
    {
        _db = db; _tenant = tenant; _user = user; _http = http;
    }

    public async Task LogAsync(
        AuditAction action, string entityType, string description,
        Guid? entityId = null, CancellationToken cancellationToken = default)
    {
        _db.AuditLogs.Add(BuildEntry(action, entityType, description, entityId));

        try { await _db.SaveChangesAsync(cancellationToken); }
        catch { /* audit must never break the main flow */ }
    }

    public void LogInTransaction(
        AuditAction action, string entityType, string description,
        Guid? entityId = null)
    {
        // No SaveChangesAsync. No try/catch.
        // The caller's transaction commits this with the rest of the posting.
        // If Add throws, the caller's transaction rolls back — that is the
        // atomicity guarantee D-CORE-2 requires.
        _db.AuditLogs.Add(BuildEntry(action, entityType, description, entityId));
    }

    private AuditLog BuildEntry(
        AuditAction action, string entityType, string description, Guid? entityId)
    {
        return new AuditLog
        {
            TenantId    = _tenant.TenantId,
            UserId      = _user.UserId,
            UserRole    = _user.Role,
            Action      = action,
            EntityType  = entityType,
            EntityId    = entityId,
            Description = description,
            OccurredAt  = DateTime.UtcNow,
            IpAddress   = _http.HttpContext?.Connection?.RemoteIpAddress?.ToString(),
        };
    }
}
