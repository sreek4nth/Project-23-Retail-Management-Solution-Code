using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Inventory.StockPlaces;
using BoutiquePOS.Domain.Entities.Inventory;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W2 slice 8a/8b (NR-14): stock by place and stock transfers. Visibility and the ManageStock
// permission per shop are checked in the handlers.
[ApiController]
[Authorize(Policy = PolicyNames.RequireCashier)]
public class StockPlacesController : ControllerBase
{
    private readonly IMediator _mediator;

    public StockPlacesController(IMediator mediator) => _mediator = mediator;

    [HttpGet("api/stock-places")]
    public async Task<IActionResult> Places(CancellationToken ct) => Answer(await _mediator.Send(new ListStockPlaces_Query(), ct));

    [HttpGet("api/stock-places/{kind}/{id:guid}/stock")]
    public async Task<IActionResult> StockAt(StockLocationKind kind, Guid id, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        Answer(await _mediator.Send(new GetStockAtPlace_Query { Kind = kind, LocationId = id, Search = search, Page = page, PageSize = pageSize }, ct));

    [HttpGet("api/stock-transfers")]
    public async Task<IActionResult> Transfers([FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default) =>
        Answer(await _mediator.Send(new ListStockTransfers_Query { Page = page, PageSize = pageSize }, ct));

    [HttpPost("api/stock-transfers")]
    [RecordOperation(OperationJournal.StockTransfer)] // W2 slice 7 journal
    public async Task<IActionResult> Post(PostStockTransfer_Command command, CancellationToken ct)
    {
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;
        var result = await _mediator.Send(command, ct);
        if (result.IsSuccess && result.Data is { IsReplay: true })
            Response.Headers["Idempotent-Replayed"] = "true";
        return Answer(result);
    }

    private IActionResult Answer<T>(BoutiquePOS.Application.Common.Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            StockPlaceErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
            StockPlaceErrors.KeyConflict => Conflict(body),
            StockPlaceErrors.NotEnough => Conflict(body),
            StockPlaceErrors.PlaceNotFound => NotFound(body),
            _ => BadRequest(body),
        };
    }
}
