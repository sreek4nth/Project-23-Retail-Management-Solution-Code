// C3 DEC-06: manager PIN endpoints.
//
//   POST /api/manager-approval/set-pin
//     Self-service: authenticated manager sets or rotates their own PIN.
//     Requires the RequireManager policy - only manager/owner roles.
//
//   POST /api/manager-approval/verify-pin
//     Cashier-callable: verifies a manager's PIN and returns a single-use
//     approval token. Deliberately NOT RequireManager-gated - the cashier
//     calls this and the manager's PIN is what gets verified. Auth still
//     required so we know which cashier requested the approval.

using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.ManagerApproval.SetPin;
using BoutiquePOS.Application.Features.ManagerApproval.VerifyPin;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/manager-approval")]
[Authorize]
public class ApprovalController : ControllerBase
{
    private readonly IMediator _mediator;

    public ApprovalController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpPost("set-pin")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> SetPin([FromBody] SetManagerPin_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }

    [HttpPost("verify-pin")]
    public async Task<IActionResult> VerifyPin([FromBody] VerifyManagerPin_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }
}