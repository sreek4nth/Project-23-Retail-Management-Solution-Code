using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Tax;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.GstConfig.Setup;

public class SetupGstConfig_Handler
    : IRequestHandler<SetupGstConfig_Command, Result<SetupGstConfig_Response>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService    _audit;

    public SetupGstConfig_Handler(
        IAppDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<SetupGstConfig_Response>> Handle(
        SetupGstConfig_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var existing = await _db.GstConfigurations
            .FirstOrDefaultAsync(g => g.TenantId == tenantId && g.IsActive, cancellationToken);

        bool isNew = existing is null;

        if (isNew)
        {
            existing = new GstConfiguration
            {
                TenantId        = tenantId,
                CreatedByUserId = _user.UserId,
            };
            _db.GstConfigurations.Add(existing);
        }

        existing!.GstRegistrationNumber = request.GstRegistrationNumber.ToUpperInvariant().Trim();
        existing.LegalBusinessName      = request.LegalBusinessName.Trim();
        existing.IsInterStateEnabled    = request.IsInterStateEnabled;
        existing.DefaultGstType         = request.DefaultGstType;
        existing.UpdatedAt              = DateTime.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            isNew ? AuditAction.GstConfigurationCreated : AuditAction.GstConfigurationUpdated,
            "GstConfiguration",
            $"GST config {(isNew ? "created" : "updated")}. GSTIN: {existing.GstRegistrationNumber}",
            existing.Id, cancellationToken);

        return Result<SetupGstConfig_Response>.Success(new SetupGstConfig_Response
        {
            Id                    = existing.Id,
            GstRegistrationNumber = existing.GstRegistrationNumber,
            LegalBusinessName     = existing.LegalBusinessName,
            IsInterStateEnabled   = existing.IsInterStateEnabled,
            DefaultGstType        = existing.DefaultGstType,
            IsActive              = existing.IsActive,
            CreatedAt             = existing.CreatedAt,
            UpdatedAt             = existing.UpdatedAt ?? existing.CreatedAt,
        });
    }
}