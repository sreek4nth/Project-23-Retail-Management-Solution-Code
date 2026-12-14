using BoutiquePOS.Application.Features.Integrations.TestConnection;
using BoutiquePOS.Application.Features.Integrations.InventorySync.RunSync;
using BoutiquePOS.Application.Features.Integrations.OrderImport.RunImport;
using BoutiquePOS.Application.Features.Integrations.ProductSync.RunSync;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/integrations")]
[Authorize]
public class IntegrationSyncController : ControllerBase
{
    private readonly IMediator _mediator;

    public IntegrationSyncController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpPost("{providerId:guid}/test-connection")]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> TestConnection(Guid providerId, CancellationToken ct)
    {
        var result = await _mediator.Send(new TestConnection_Command(providerId), ct);
        return Ok(result);
    }

    [HttpPost("{providerId:guid}/sync/products")]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> SyncProducts(Guid providerId, CancellationToken ct)
    {
        var result = await _mediator.Send(new ProductSync_RunSync_Command(providerId), ct);
        return Ok(result);
    }

    [HttpPost("{providerId:guid}/sync/inventory")]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> SyncInventory(Guid providerId, CancellationToken ct)
    {
        var result = await _mediator.Send(new InventorySync_RunSync_Command(providerId), ct);
        return Ok(result);
    }

    [HttpPost("{providerId:guid}/sync/orders")]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> SyncOrders(Guid providerId, [FromQuery] DateTime? since, CancellationToken ct)
    {
        var result = await _mediator.Send(new OrderImport_RunImport_Command(providerId, since), ct);
        return Ok(result);
    }
}
