using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Operations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W2 slice 7 (check W2-08): operation status view. Cashiers see their own operations;
// owner / manager see the shops they can see (checked in the handler).
[ApiController]
[Route("api/operations")]
[Authorize(Policy = PolicyNames.RequireCashier)]
public class OperationsController : ControllerBase
{
    private readonly IMediator _mediator;

    public OperationsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] ListOperations_Query query, CancellationToken ct)
    {
        var result = await _mediator.Send(query, ct);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    // W5.1-3 (W5.1-03): measured server posting times per operation type (owner / manager; shop scope in the handler).
    [HttpGet("timings")]
    public async Task<IActionResult> Timings([FromQuery] GetOperationTimings_Query query, CancellationToken ct)
    {
        var result = await _mediator.Send(query, ct);
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code == OperationTimingErrors.Forbidden ? StatusCode(StatusCodes.Status403Forbidden, body) : BadRequest(body);
    }
}
