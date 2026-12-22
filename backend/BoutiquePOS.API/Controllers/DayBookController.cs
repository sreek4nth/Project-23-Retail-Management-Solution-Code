using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.DayBook;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W4 slice 4 (NR-18, CTL-04; check W4-03): shop expenses and the printable DayBook.
//   POST /api/expenses              any signed-in staff; cash only from the recorder's own open shift,
//                                   UPI/card only owner or manager (checked in the handler)
//   GET  /api/expenses?shopId&date  owner or manager who can see the shop
//   GET  /api/daybook?shopId&date   owner or manager who can see the shop
//   POST /api/daybook/close         owner or manager; every shift of the day closed; again only with a note
//   GET  /api/tenders?shopId&date   W4 slice 5: UPI/card payments of the day with their check state
//   POST /api/tenders/check         W4 slice 5: owner or manager marks one Matched (statement ref) or Exception (note)
[ApiController]
[Authorize]
public class DayBookController : ControllerBase
{
    private readonly IMediator _mediator;
    public DayBookController(IMediator mediator) => _mediator = mediator;

    [Authorize(Policy = PolicyNames.RequireCashier)]
    [HttpPost("api/expenses")]
    [RecordOperation(OperationJournal.Expense)] // W4 slice 8: journal only (Idempotency-Key header)
    public async Task<IActionResult> RecordExpense([FromBody] RecordExpense_Command command)
    {
        command.OperationKey = OperationKey();
        var result = await _mediator.Send(command);
        if (result.IsSuccess) return Ok(result.Data);
        return result.Code == ExpenseErrors.Forbidden
            ? StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code })
            : BadRequest(new { error = result.Error, code = result.Code });
    }

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("api/expenses")]
    public async Task<IActionResult> Expenses([FromQuery] Guid shopId, [FromQuery] DateOnly date)
        => Reply(await _mediator.Send(new GetExpenses_Query { ShopId = shopId, BusinessDate = date }));

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("api/daybook")]
    public async Task<IActionResult> Get([FromQuery] Guid shopId, [FromQuery] DateOnly date)
        => Reply(await _mediator.Send(new GetDayBook_Query { ShopId = shopId, BusinessDate = date }));

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("api/daybook/close")]
    [RecordOperation(OperationJournal.DayBookClose)] // W4 slice 8
    public async Task<IActionResult> Close([FromBody] CloseDayBook_Command command)
    {
        command.OperationKey = OperationKey();
        var result = await _mediator.Send(command);
        if (result.IsSuccess) return Ok(result.Data);
        return result.Code switch
        {
            DayBookErrors.Forbidden or DayBookErrors.ShopNotAllowed => StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code }),
            DayBookErrors.ShiftOpen or DayBookErrors.NoteRequired => Conflict(new { error = result.Error, code = result.Code }),
            _ => BadRequest(new { error = result.Error, code = result.Code }),
        };
    }

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("api/tenders")]
    public async Task<IActionResult> Tenders([FromQuery] Guid shopId, [FromQuery] DateOnly date)
        => Reply(await _mediator.Send(new GetTenders_Query { ShopId = shopId, BusinessDate = date }));

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("api/tenders/check")]
    [RecordOperation(OperationJournal.TenderCheck)] // W4 slice 8
    public async Task<IActionResult> CheckTender([FromBody] CheckTender_Command command)
    {
        command.OperationKey = OperationKey();
        var result = await _mediator.Send(command);
        if (result.IsSuccess) return Ok(result.Data);
        return result.Code switch
        {
            DayBookErrors.Forbidden or DayBookErrors.ShopNotAllowed => StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code }),
            TenderErrors.NotFound => NotFound(new { error = result.Error, code = result.Code }),
            TenderErrors.ReferenceUsed or TenderErrors.Unchanged => Conflict(new { error = result.Error, code = result.Code }),
            _ => BadRequest(new { error = result.Error, code = result.Code }),
        };
    }

    // W4 slice 8: the operation ID comes from the Idempotency-Key header only.
    private string? OperationKey() => Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;

    private IActionResult Reply<T>(BoutiquePOS.Application.Common.Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        return result.Code is DayBookErrors.Forbidden or DayBookErrors.ShopNotAllowed
            ? StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code })
            : BadRequest(new { error = result.Error, code = result.Code });
    }
}
