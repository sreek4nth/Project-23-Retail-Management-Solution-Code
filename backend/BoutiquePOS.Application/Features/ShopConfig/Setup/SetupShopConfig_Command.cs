using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.ShopConfig.Setup;

public class SetupShopConfig_Command : IRequest<Result<SetupShopConfig_Response>>
{
    public TimeSpan BusinessDayCutoffLocal   { get; set; } = new TimeSpan(4, 0, 0);
    public string   TimezoneId               { get; set; } = "Asia/Kolkata";
    public decimal  CashierCashVarianceLimit { get; set; } = 100.00m;

    /// <summary>Null = keep the current value (default 1000.00 on first setup).</summary>
    public decimal? CashierReturnApprovalLimit { get; set; }
}

public class SetupShopConfig_Response
{
    public Guid     Id                       { get; set; }
    public TimeSpan BusinessDayCutoffLocal   { get; set; }
    public string   TimezoneId               { get; set; } = string.Empty;
    public decimal  CashierCashVarianceLimit { get; set; }
    public decimal  CashierReturnApprovalLimit { get; set; }
    public DateTime CreatedAt                { get; set; }
    public DateTime UpdatedAt                { get; set; }
}