using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Shifts;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ShopConfig.Get;

public class GetShopConfig_Query : IRequest<Result<GetShopConfig_Response>> { }

public class GetShopConfig_Response
{
    public Guid     Id                       { get; set; }
    public TimeSpan BusinessDayCutoffLocal   { get; set; }
    public string   TimezoneId               { get; set; } = string.Empty;
    public decimal  CashierCashVarianceLimit { get; set; }
    public decimal  CashierReturnApprovalLimit { get; set; }
    public DateTime CreatedAt                { get; set; }
    public DateTime UpdatedAt                { get; set; }
}

public class GetShopConfig_Handler
    : IRequestHandler<GetShopConfig_Query, Result<GetShopConfig_Response>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetShopConfig_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<GetShopConfig_Response>> Handle(
        GetShopConfig_Query query, CancellationToken cancellationToken)
    {
        var config = await _db.ShopConfigurations
            .FirstOrDefaultAsync(
                c => c.TenantId == _tenant.TenantId,
                cancellationToken);

        if (config is null)
        {
            // ADR 005 D9: a missing row is equivalent to the defaults.
            var defaults = new ShopConfiguration();
            return Result<GetShopConfig_Response>.Success(new GetShopConfig_Response
            {
                Id                       = Guid.Empty,
                BusinessDayCutoffLocal   = defaults.BusinessDayCutoffLocal,
                TimezoneId               = defaults.TimezoneId,
                CashierCashVarianceLimit = defaults.CashierCashVarianceLimit,
                CashierReturnApprovalLimit = defaults.CashierReturnApprovalLimit,
                CreatedAt                = DateTime.MinValue,
                UpdatedAt                = DateTime.MinValue,
            });
        }

        return Result<GetShopConfig_Response>.Success(new GetShopConfig_Response
        {
            Id                       = config.Id,
            BusinessDayCutoffLocal   = config.BusinessDayCutoffLocal,
            TimezoneId               = config.TimezoneId,
            CashierCashVarianceLimit = config.CashierCashVarianceLimit,
            CashierReturnApprovalLimit = config.CashierReturnApprovalLimit,
            CreatedAt                = config.CreatedAt,
            UpdatedAt                = config.UpdatedAt ?? config.CreatedAt,
        });
    }
}