using BoutiquePOS.Application.Features.Shifts.Current;
using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Approvals.RequestCashVarianceToken;
using BoutiquePOS.Application.Features.Approvals.RequestShiftReopenToken;
using BoutiquePOS.Application.Features.Shifts.Close;
using BoutiquePOS.Application.Features.Shifts.Get;
using BoutiquePOS.Application.Features.Shifts.List;
using BoutiquePOS.Application.Features.Shifts.OpenShift;
using BoutiquePOS.Application.Features.Shifts.RecordCashMovement;
using BoutiquePOS.Application.Features.Shifts.Reopen;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/shifts")]
[Authorize]
public class ShiftsController : ControllerBase
{
    private readonly IMediator _mediator;
    public ShiftsController(IMediator mediator) => _mediator = mediator;

    // A02-F01 (01 Dec 2026): the ownership-rejection codes from Close and
    // RecordCashMovement are authorization failures, not validation errors -
    // they must be 403, not 400. Every other failure code on every other
    // action keeps returning BadRequest exactly as before; this helper is
    // used only by Close and RecordCashMovement.
    private IActionResult FromResult<T>(Result<T> r) =>
        r.Code is "shift_close_forbidden" or "cash_movement_forbidden"
            or BoutiquePOS.Application.Common.LegacyReportScope.OutsideYourShops   // W6-0b: another shop's shift
            ? StatusCode(StatusCodes.Status403Forbidden, new { error = r.Error, code = r.Code })
            : BadRequest(new { error = r.Error, code = r.Code });

    // C4 P0-6: cashiers open their own shift (the handler restricts a cashier
    // to CashierUserId = self; managers/owners may open for any cashier).
    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Open(OpenShift_Command cmd, CancellationToken ct)
    {
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }

    [HttpPost("{shiftId:guid}/cash-movements")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> RecordCashMovement(
        Guid shiftId, RecordCashMovement_Command cmd, CancellationToken ct)
    {
        cmd.ShiftId = shiftId;
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return FromResult(result);
        return Ok(result.Data);
    }

    [HttpPost("{shiftId:guid}/close")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Close(
        Guid shiftId, CloseShift_Command cmd, CancellationToken ct)
    {
        cmd.ShiftId = shiftId;
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return FromResult(result);
        return Ok(result.Data);
    }

    [HttpPost("{shiftId:guid}/reopen")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Reopen(
        Guid shiftId, ReopenShift_Command cmd, CancellationToken ct)
    {
        cmd.ShiftId = shiftId;
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }

    [HttpPost("{shiftId:guid}/variance-token")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> RequestVarianceToken(
        Guid shiftId, RequestCashVarianceToken_Command cmd, CancellationToken ct)
    {
        cmd.ShiftId = shiftId;
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }

    [HttpPost("{shiftId:guid}/reopen-token")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> RequestReopenToken(
        Guid shiftId, RequestShiftReopenToken_Command cmd, CancellationToken ct)
    {
        cmd.ShiftId = shiftId;
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }

    // C4 P0-6: the caller's open shift (204 when none). Blind count: no expected cash.
    [HttpGet("current")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Current(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetCurrentShift_Query(), ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error, code = result.Code });
        return result.Data is null ? NoContent() : Ok(result.Data);
    }

    [HttpGet("{shiftId:guid}")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Get(Guid shiftId, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetShift_Query { ShiftId = shiftId }, ct);
        if (!result.IsSuccess) return FromResult(result);
        return Ok(result.Data);
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> List([FromQuery] ListShifts_Query query, CancellationToken ct)
    {
        var result = await _mediator.Send(query, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }
}
