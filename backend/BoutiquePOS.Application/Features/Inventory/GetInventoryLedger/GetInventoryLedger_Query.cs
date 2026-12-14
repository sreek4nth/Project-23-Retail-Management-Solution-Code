using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Inventory.GetInventoryLedger;

public class GetInventoryLedger_Query : IRequest<Result<List<GetInventoryLedger_Response>>>
{
    public Guid? ProductVariantId { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
}
