using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Organization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

/// <summary>
/// W1 slice 8b (ADM-20/OPS-21/OPS-22): time-limited support access. Owner only.
/// </summary>
[ApiController]
[Route("api/organization/support-access")]
[Authorize(Policy = PolicyNames.RequireOwner)]
public class SupportAccessController : ControllerBase
{
    private readonly IMediator _mediator;

    public SupportAccessController(IMediator mediator) => _mediator = mediator;

    public class SupportAccount_Request
    {
        public bool IsSupportAccount { get; set; }
    }

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var result = await _mediator.Send(new SupportAccess_Get_Query());
        return Ok(result.Data);
    }

    [HttpPut("accounts/{userId:guid}")]
    public async Task<IActionResult> SetAccount(Guid userId, [FromBody] SupportAccount_Request body)
    {
        var result = await _mediator.Send(new SupportAccount_Set_Command { UserId = userId, IsSupportAccount = body.IsSupportAccount });
        return result.IsSuccess ? NoContent() : Failure(result.Code, result.Error);
    }

    [HttpPost("grants")]
    public async Task<IActionResult> OpenGrant([FromBody] SupportGrant_Open_Command command)
    {
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPost("grants/{grantId:guid}/stop")]
    public async Task<IActionResult> StopGrant(Guid grantId)
    {
        var result = await _mediator.Send(new SupportGrant_Stop_Command { GrantId = grantId });
        return result.IsSuccess ? NoContent() : Failure(result.Code, result.Error);
    }

    private IActionResult Failure(string? code, string? error) => code switch
    {
        "NOT_FOUND" => NotFound(new { error }),
        "ALREADY_OPEN" => Conflict(new { error }),
        _ => BadRequest(new { error }),
    };
}
