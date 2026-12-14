using BoutiquePOS.Application.Features.DamagedStock;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/damaged-stock")]
[Authorize]
public class DamagedStockController : ControllerBase
{
    private readonly IMediator _mediator;

    public DamagedStockController(IMediator mediator) => _mediator = mediator;

    [HttpPost("dispose")]
    public async Task<IActionResult> Dispose([FromBody] DisposeStock_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }

    // C4 follow-up: the manager-approval token DisposeStock_Handler requires for
    // Quarantine/WriteOff/Reinstatement had no issuer anywhere in the API - a
    // cashier could never actually obtain one. This mirrors
    // /api/manager-approval/verify-pin (RequestSaleVoidToken's pattern): any
    // authenticated role may call it (the manager's own PIN is what is checked).
    [HttpPost("approval-token")]
    public async Task<IActionResult> RequestApprovalToken(
        [FromBody] RequestDamagedStockToken_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }
}