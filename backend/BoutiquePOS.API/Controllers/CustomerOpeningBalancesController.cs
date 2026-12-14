using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.CustomerOpeningBalance;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// C4 final run (09 Dec 2026) — G-01 customer opening due. Owner/Manager only at
// the API (G-05 maintainer decision: "customer opening balance posting").
[ApiController]
[Route("api/customers/{customerId:guid}/opening-balance")]
[Authorize(Policy = PolicyNames.OwnerOrManager)]
public class CustomerOpeningBalancesController : ControllerBase
{
    private readonly IMediator _mediator;
    public CustomerOpeningBalancesController(IMediator mediator) => _mediator = mediator;

    // GET /api/customers/{customerId}/opening-balance — history incl. reversals.
    [HttpGet]
    public async Task<IActionResult> Get(Guid customerId, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetCustomerOpeningBalances_Query { CustomerId = customerId }, ct);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    // POST /api/customers/{customerId}/opening-balance
    [HttpPost]
    public async Task<IActionResult> Post(Guid customerId, [FromBody] PostCustomerOpeningBalance_Command command,
        CancellationToken ct = default)
    {
        command.CustomerId = customerId;
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess)
        {
            if (result.Code == "opening_balance_exists")
                return Conflict(new { error = result.Error, code = result.Code });
            return BadRequest(new { error = result.Error, code = result.Code });
        }
        return StatusCode(201, result.Data);
    }

    // POST /api/customers/{customerId}/opening-balance/{ledgerId}/reverse
    [HttpPost("{ledgerId:guid}/reverse")]
    public async Task<IActionResult> Reverse(Guid customerId, Guid ledgerId,
        [FromBody] ReverseCustomerOpeningBalance_Command command, CancellationToken ct = default)
    {
        command.CustomerId = customerId;
        command.LedgerId = ledgerId;
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }
}
