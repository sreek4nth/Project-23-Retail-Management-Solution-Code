using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.AuditLog.GetLogs;

public class GetAuditLogs_Query : IRequest<Result<GetAuditLogs_Response>>
{
    public int          Page     { get; set; } = 1;
    public int          PageSize { get; set; } = 20;
    public DateTime?    FromDate { get; set; }
    public DateTime?    ToDate   { get; set; }
    public AuditAction? Action   { get; set; }

    // Phase 9 — added to support scoping the audit trail to a single entity
    // (e.g. a specific PurchaseOrder or GoodsReceipt). Fully backward-compatible:
    // existing callers that omit these two fields are unaffected.
    public string?       EntityType { get; set; }
    public Guid?         EntityId   { get; set; }
}

public class AuditLogEntry_Response
{
    public Guid     Id          { get; set; }
    public Guid     UserId      { get; set; }
    public string   UserRole    { get; set; } = string.Empty;
    public string   Action      { get; set; } = string.Empty;
    public string   EntityType  { get; set; } = string.Empty;
    public Guid?    EntityId    { get; set; }
    public string   Description { get; set; } = string.Empty;
    public DateTime OccurredAt  { get; set; }
    public string?  IpAddress   { get; set; }
}

public class GetAuditLogs_Response
{
    public List<AuditLogEntry_Response> Items      { get; set; } = new();
    public int                          TotalCount { get; set; }
    public int                          Page       { get; set; }
    public int                          PageSize   { get; set; }
}

public class GetAuditLogs_Handler
    : IRequestHandler<GetAuditLogs_Query, Result<GetAuditLogs_Response>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    private readonly ICurrentUserContext _user;

    public GetAuditLogs_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db; _tenant = tenant; _user = user;
    }

    public async Task<Result<GetAuditLogs_Response>> Handle(
        GetAuditLogs_Query query, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // W5.1-0a (GAP-W5-001): audit rows have no shop, so the log shows every shop's activity. Only a user
        // who may see every shop may read it.
        if (!await LegacyReportScope.WholeBusinessAllowedAsync(_db, tenantId, _user, cancellationToken))
            return Result<GetAuditLogs_Response>.Failure(LegacyReportScope.WholeBusinessOnly, LegacyReportScope.OutsideYourShops);

        var q = _db.AuditLogs.Where(a => a.TenantId == tenantId);

        if (query.FromDate.HasValue)
            q = q.Where(a => a.OccurredAt >= query.FromDate.Value.ToUniversalTime());

        if (query.ToDate.HasValue)
            q = q.Where(a => a.OccurredAt < query.ToDate.Value.ToUniversalTime().AddDays(1));

        if (query.Action.HasValue)
            q = q.Where(a => a.Action == query.Action.Value);

        // Phase 9 — entity-scoped filtering (e.g. full audit trail for one PurchaseOrder)
        if (!string.IsNullOrWhiteSpace(query.EntityType))
            q = q.Where(a => a.EntityType == query.EntityType);

        if (query.EntityId.HasValue)
            q = q.Where(a => a.EntityId == query.EntityId.Value);

        var total = await q.CountAsync(cancellationToken);

        var items = await q
            .OrderByDescending(a => a.OccurredAt)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(a => new AuditLogEntry_Response
            {
                Id          = a.Id,
                UserId      = a.UserId,
                UserRole    = a.UserRole,
                Action      = a.Action.ToString(),
                EntityType  = a.EntityType,
                EntityId    = a.EntityId,
                Description = a.Description,
                OccurredAt  = a.OccurredAt,
                IpAddress   = a.IpAddress,
            })
            .ToListAsync(cancellationToken);

        return Result<GetAuditLogs_Response>.Success(new GetAuditLogs_Response
        {
            Items      = items,
            TotalCount = total,
            Page       = query.Page,
            PageSize   = query.PageSize,
        });
    }
}
