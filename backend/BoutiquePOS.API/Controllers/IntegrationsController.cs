using BoutiquePOS.Application.Features.Integrations.ConfigureProvider;
using BoutiquePOS.Application.Features.Integrations.GetProviders;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/integrations/providers")]
[Authorize]
public class IntegrationsController : ControllerBase
{
    private readonly IMediator _mediator;

    public IntegrationsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [Authorize(Policy = "RequireManager")]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetProviders_Query(), ct);
        return Ok(result);
    }

    [HttpPost]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> Configure([FromBody] ConfigureProvider_Command command, CancellationToken ct)
    {
        var result = await _mediator.Send(command, ct);
        return Ok(result);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> Update(Guid id, [FromBody] ConfigureProvider_Command command, CancellationToken ct)
    {
        // ConfigureProvider is an upsert keyed by (tenant, providerType), so update
        // reuses the same handler as create — the route id is accepted for REST
        // consistency with the rest of the API but the upsert key is ProviderType.
        var result = await _mediator.Send(command, ct);
        return Ok(result);
    }
}
