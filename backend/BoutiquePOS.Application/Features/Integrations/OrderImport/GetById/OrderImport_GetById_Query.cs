using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.OrderImport.GetById;

public record OrderImport_GetById_Query(Guid ExternalOrderId) : IRequest<OrderImport_GetById_Response>;
