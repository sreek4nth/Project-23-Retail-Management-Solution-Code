using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Commission;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W5 slice 1 (NR-19, ADM-13; check W5-01): painters and commission (mechanism; DEC-08 not approved).
//   GET  /api/painters                       counter: active names; owner/manager: with balances
//   POST /api/painters                       owner or manager: add or change a painter
//   GET  /api/painters/{id}/statement        owner or manager
//   POST /api/painters/{id}/payouts          owner or manager; Idempotency-Key; never above the balance
//   POST /api/painters/link                  cashier of the bill (same day) or owner/manager; Idempotency-Key; once
//   GET  /api/commission/rules               owner or manager
//   POST /api/commission/rules               owner: a new version from now
[ApiController]
[Authorize]
public class CommissionController : ControllerBase
{
    private readonly IMediator _mediator;
    public CommissionController(IMediator mediator) => _mediator = mediator;

    [Authorize(Policy = PolicyNames.RequireCashier)]
    [HttpGet("api/painters")]
    public async Task<IActionResult> List([FromQuery] bool includeInactive = false)
        => Reply(await _mediator.Send(new ListPainters_Query { IncludeInactive = includeInactive }));

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("api/painters")]
    public async Task<IActionResult> Save([FromBody] SavePainter_Command command) => Reply(await _mediator.Send(command));

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("api/painters/{id:guid}/statement")]
    public async Task<IActionResult> Statement(Guid id) => Reply(await _mediator.Send(new GetPainterStatement_Query { PainterId = id }));

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("api/painters/{id:guid}/payouts")]
    [RecordOperation(OperationJournal.CommissionPayout)]
    public async Task<IActionResult> Pay(Guid id, [FromBody] PayCommission_Command command)
    {
        command.PainterId = id;
        command.OperationKey = OperationKey();
        return Reply(await _mediator.Send(command));
    }

    [Authorize(Policy = PolicyNames.RequireCashier)]
    [HttpPost("api/painters/link")]
    [RecordOperation(OperationJournal.PainterLink)]
    public async Task<IActionResult> Link([FromBody] LinkPainter_Command command)
    {
        command.OperationKey = OperationKey();
        return Reply(await _mediator.Send(command));
    }

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("api/commission/rules")]
    public async Task<IActionResult> Rules() => Reply(await _mediator.Send(new GetCommissionRules_Query()));

    [Authorize(Policy = PolicyNames.RequireOwner)]
    [HttpPost("api/commission/rules")]
    public async Task<IActionResult> SetRule([FromBody] SetCommissionRule_Command command) => Reply(await _mediator.Send(command));

    private string? OperationKey() =>
        Request.Headers.TryGetValue("Idempotency-Key", out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;

    private IActionResult Reply<T>(Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            CommissionErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
            CommissionErrors.NotFound => NotFound(body),
            CommissionErrors.AlreadyLinked or OperationClaim.KeyConflict => Conflict(body),
            _ => BadRequest(body),
        };
    }
}
