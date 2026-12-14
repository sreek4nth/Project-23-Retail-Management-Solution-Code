using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Inventory.GetCurrentStock;

public class GetCurrentStock_Query : IRequest<Result<List<GetCurrentStock_Response>>>
{
    /// <summary>Optional: filter to a single variant.</summary>
    public Guid? ProductVariantId { get; set; }

    /// <summary>Optional: filter to all variants of a product.</summary>
    public Guid? ProductId { get; set; }
}
