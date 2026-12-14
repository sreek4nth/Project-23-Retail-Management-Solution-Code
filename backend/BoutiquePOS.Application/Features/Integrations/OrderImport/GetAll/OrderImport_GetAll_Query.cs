using BoutiquePOS.Domain.Enums;
using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.OrderImport.GetAll;

public record OrderImport_GetAll_Query(Guid? IntegrationProviderId, ExternalOrderImportStatus? Status) : IRequest<List<OrderImport_GetAll_Response>>;
