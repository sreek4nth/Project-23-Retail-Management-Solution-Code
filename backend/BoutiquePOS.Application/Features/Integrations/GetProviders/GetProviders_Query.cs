using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.GetProviders;

public record GetProviders_Query : IRequest<List<GetProviders_Response>>;
