using BoutiquePOS.Application.Features.Inventory.LowStockConfiguration;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BoutiquePOS.API.Authorization;
namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/low-stock-config")]
[Authorize]
public class LowStockConfigController : ControllerBase
{
    private readonly IMediator _mediator;

    public LowStockConfigController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns the low stock threshold for a specific product variant.
    /// Returns 404 if no threshold has been configured.
    /// </summary>
    [HttpGet("{variantId:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> GetConfig(
        Guid variantId,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new GetLowStockConfig_Query { ProductVariantId = variantId },
            cancellationToken);

        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });

        return Ok(result.Data);
    }

    /// <summary>
    /// Creates or updates the low stock threshold for a product variant.
    /// Idempotent — calling again with a new threshold updates the existing config.
    /// </summary>
    [HttpPut("{variantId:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> SetConfig(
        Guid variantId,
        [FromBody] SetLowStockConfig_Command command,
        CancellationToken cancellationToken)
    {
        command.ProductVariantId = variantId;

        var result = await _mediator.Send(command, cancellationToken);

        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });

        return Ok(result.Data);
    }
}
