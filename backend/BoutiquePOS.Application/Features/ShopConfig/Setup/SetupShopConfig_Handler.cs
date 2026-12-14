using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ShopConfig.Setup;

public class SetupShopConfig_Handler
    : IRequestHandler<SetupShopConfig_Command, Result<SetupShopConfig_Response>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly IAuditLogService    _audit;

    public SetupShopConfig_Handler(
        IAppDbContext db, ITenantContext tenant, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _audit = audit;
    }

    public async Task<Result<SetupShopConfig_Response>> Handle(
        SetupShopConfig_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var existing = await _db.ShopConfigurations
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);

        bool isNew = existing is null;

        if (isNew)
        {
            existing = new ShopConfiguration { TenantId = tenantId };
            _db.ShopConfigurations.Add(existing);
        }

        existing!.BusinessDayCutoffLocal   = request.BusinessDayCutoffLocal;
        existing.TimezoneId                = request.TimezoneId.Trim();
        existing.CashierCashVarianceLimit  = request.CashierCashVarianceLimit;
        if (request.CashierReturnApprovalLimit.HasValue)
            existing.CashierReturnApprovalLimit = request.CashierReturnApprovalLimit.Value;
        existing.UpdatedAt                 = DateTime.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(
            isNew ? AuditAction.ShopConfigurationCreated : AuditAction.ShopConfigurationUpdated,
            "ShopConfiguration",
            $"Shop config {(isNew ? "created" : "updated")}. Timezone: {existing.TimezoneId}, cutoff: {existing.BusinessDayCutoffLocal}",
            existing.Id, cancellationToken);

        return Result<SetupShopConfig_Response>.Success(new SetupShopConfig_Response
        {
            Id                       = existing.Id,
            BusinessDayCutoffLocal   = existing.BusinessDayCutoffLocal,
            TimezoneId               = existing.TimezoneId,
            CashierCashVarianceLimit = existing.CashierCashVarianceLimit,
            CashierReturnApprovalLimit = existing.CashierReturnApprovalLimit,
            CreatedAt                = existing.CreatedAt,
            UpdatedAt                = existing.UpdatedAt ?? existing.CreatedAt,
        });
    }
}