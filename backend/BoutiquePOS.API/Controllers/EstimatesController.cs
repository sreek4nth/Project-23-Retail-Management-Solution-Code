using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Estimates;
using BoutiquePOS.Domain.Entities.Estimates;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W2 slice 6a (NR-08, NR-09): estimates. Any signed-in seller (cashier and up); shop access and
// rate choice are checked in the handlers.
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = PolicyNames.RequireCashier)]
public class EstimatesController : ControllerBase
{
    private readonly IMediator _mediator;

    public EstimatesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] EstimateStatus? status,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ListEstimates_Query { Search = search, Status = status, Page = page, PageSize = pageSize }, ct);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetEstimate_Query { EstimateId = id }, ct);
        return result.IsSuccess ? Ok(result.Data) : NotFound(new { error = result.Error, code = result.Code });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveEstimate_Command command, CancellationToken ct)
    {
        command.EstimateId = null;
        var result = await _mediator.Send(command, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id = result.Data!.EstimateId }, result.Data)
            : ToError(result.Error, result.Code);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveEstimate_Command command, CancellationToken ct)
    {
        command.EstimateId = id;
        var result = await _mediator.Send(command, ct);
        return result.IsSuccess ? Ok(result.Data) : ToError(result.Error, result.Code);
    }

    [HttpPost("{id:guid}/clone")]
    public async Task<IActionResult> Clone(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new CloneEstimate_Command { EstimateId = id }, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id = result.Data!.EstimateId }, result.Data)
            : ToError(result.Error, result.Code);
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, [FromQuery] int expectedVersion, CancellationToken ct)
    {
        var result = await _mediator.Send(new CancelEstimate_Command { EstimateId = id, ExpectedVersion = expectedVersion }, ct);
        return result.IsSuccess ? Ok(result.Data) : ToError(result.Error, result.Code);
    }

    private IActionResult ToError(string? error, string? code) => code switch
    {
        EstimateErrors.NotFound => NotFound(new { error, code }),
        EstimateErrors.Changed => Conflict(new { error, code }),
        "shop_access_denied" or "rate_choice_not_allowed" => StatusCode(403, new { error, code }),
        _ => BadRequest(new { error, code }),
    };
}
