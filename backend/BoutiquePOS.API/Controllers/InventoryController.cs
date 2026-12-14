using BoutiquePOS.Application.Features.Inventory.GetCurrentStock;
using BoutiquePOS.Application.Features.Inventory.GetInventoryLedger;
using BoutiquePOS.Application.Features.Inventory.GetInventoryValuation;
using BoutiquePOS.Application.Features.Inventory.GetLowStock;
using BoutiquePOS.Application.Features.Inventory.StockAdjustment;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BoutiquePOS.API.Authorization;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/inventory")]
[Authorize]
public class InventoryController : ControllerBase
{
    private readonly IMediator _mediator;

    public InventoryController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns current on-hand stock. Optionally filter by variant or product.
    /// </summary>
    [HttpGet("current-stock")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetCurrentStock(
        [FromQuery] Guid? productVariantId,
        [FromQuery] Guid? productId,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new GetCurrentStock_Query
            {
                ProductVariantId = productVariantId,
                ProductId = productId
            },
            cancellationToken);

        return Ok(result.Data);
    }

    /// <summary>
    /// Returns the full inventory ledger (audit log). Optionally filter by variant and date range.
    /// </summary>
    [HttpGet("ledger")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> GetLedger(
        [FromQuery] Guid? productVariantId,
        [FromQuery] DateTime? fromDate,
        [FromQuery] DateTime? toDate,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new GetInventoryLedger_Query
            {
                ProductVariantId = productVariantId,
                FromDate = fromDate,
                ToDate = toDate
            },
            cancellationToken);

        return Ok(result.Data);
    }

    /// <summary>
    /// Returns inventory valuation summary (total value = qty × cost price per variant).
    /// </summary>
    [HttpGet("valuation")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> GetValuation(CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new GetInventoryValuation_Query(),
            cancellationToken);

        return Ok(result.Data);
    }

    /// <summary>
    /// Returns all variants whose on-hand quantity is at or below their configured threshold.
    /// </summary>
    [HttpGet("low-stock")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetLowStock(CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new GetLowStock_Query(),
            cancellationToken);

        return Ok(result.Data);
    }

    /// <summary>
    /// Applies a signed stock adjustment (damage, loss, theft, correction, found stock).
    /// </summary>
    [HttpPost("adjustments")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> AdjustStock(
        [FromBody] AdjustStock_Command command,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);

        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });

        return Ok(result.Data);
    }
}