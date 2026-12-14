using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Inventory.LowStockConfiguration;

public class GetLowStockConfig_Query : IRequest<Result<GetLowStockConfig_Response>>
{
    public Guid ProductVariantId { get; set; }
}
