using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Inventory.LowStockConfiguration;

public class SetLowStockConfig_Command : IRequest<Result<SetLowStockConfig_Response>>
{
    public Guid ProductVariantId { get; set; }
    public int ThresholdQuantity { get; set; }
}
