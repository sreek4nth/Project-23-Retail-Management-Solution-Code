using BoutiquePOS.Application.Features.Inventory.StockEntry;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BoutiquePOS.API.Authorization;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/stock-entries")]
[Authorize]
public class StockEntryController : ControllerBase
{
    private readonly IMediator _mediator;

    public StockEntryController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Records a stock receipt for a product variant.
    /// Increments on-hand quantity and writes an immutable ledger row.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> AddStockEntry(
        [FromBody] AddStockEntry_Command command,
        CancellationToken cancellationToken)
    {
        // W6-0a (GAP-W6-003): the key makes a retry return the first entry instead of adding stock again.
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;
        var result = await _mediator.Send(command, cancellationToken);

        if (!result.IsSuccess)
            return result.Code == StockEntryErrors.KeyConflict
                ? Conflict(new { error = result.Error, code = result.Code })
                : BadRequest(new { error = result.Error, code = result.Code });

        return CreatedAtAction(
            nameof(AddStockEntry),
            new { id = result.Data!.StockEntryId },
            result.Data);
    }
}
