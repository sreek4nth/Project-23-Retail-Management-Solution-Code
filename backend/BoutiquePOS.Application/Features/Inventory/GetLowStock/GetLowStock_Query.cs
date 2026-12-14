using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Inventory.GetLowStock;

public class GetLowStock_Query : IRequest<Result<List<GetLowStock_Response>>> { }
