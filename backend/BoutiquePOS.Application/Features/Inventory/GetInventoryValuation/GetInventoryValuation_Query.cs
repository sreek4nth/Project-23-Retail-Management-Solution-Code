using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Inventory.GetInventoryValuation;

public class GetInventoryValuation_Query : IRequest<Result<GetInventoryValuation_Response>> { }
