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
        [FromQuery] Guid? categoryId, [FromQuery] Guid? brandId, [FromQuery] bool noBrand = false,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        Answer(await _mediator.Send(new GetStockAtPlace_Query
        {
            Kind = kind, LocationId = id, Search = search, CategoryId = categoryId, BrandId = brandId, NoBrand = noBrand,
            Page = page, PageSize = pageSize,
        }, ct));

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

    // W2 slice 8c: stock counts with manager approval
    [HttpGet("api/stock-counts")]
    public async Task<IActionResult> Counts([FromQuery] StockCountStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default) =>
        Answer(await _mediator.Send(new ListStockCounts_Query { Status = status, Page = page, PageSize = pageSize }, ct));

    [HttpPost("api/stock-counts")]
    public async Task<IActionResult> SubmitCount(SubmitStockCount_Command command, CancellationToken ct) =>
        Answer(await _mediator.Send(command, ct));

    [HttpPost("api/stock-counts/{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] DecisionBody? body, CancellationToken ct) =>
        Answer(await _mediator.Send(new DecideStockCount_Command { StockCountId = id, Approve = true, Note = body?.Note }, ct));

    [HttpPost("api/stock-counts/{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] DecisionBody? body, CancellationToken ct) =>
        Answer(await _mediator.Send(new DecideStockCount_Command { StockCountId = id, Approve = false, Note = body?.Note }, ct));

    public sealed class DecisionBody
    {
        public string? Note { get; set; }
    }

    // W2 slice 8c: minimum stock per place and the reorder list (NR-15)
    [HttpGet("api/stock-places/{kind}/{id:guid}/minimums")]
    public async Task<IActionResult> Minimums(StockLocationKind kind, Guid id, [FromQuery] bool belowOnly = false, CancellationToken ct = default) =>
        Answer(await _mediator.Send(new GetPlaceMinimums_Query { Kind = kind, LocationId = id, BelowOnly = belowOnly }, ct));

    [HttpPut("api/stock-places/{kind}/{id:guid}/minimums/{variantId:guid}")]
    public async Task<IActionResult> SetMinimum(StockLocationKind kind, Guid id, Guid variantId, [FromBody] MinimumBody body, CancellationToken ct) =>
        Answer(await _mediator.Send(new SetPlaceMinimum_Command { Kind = kind, LocationId = id, ProductVariantId = variantId, MinimumQuantity = body.MinimumQuantity }, ct));

    public sealed class MinimumBody
    {
        public decimal MinimumQuantity { get; set; }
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
            StockPlaceErrors.CrossEntity => Conflict(body),
            StockPlaceErrors.PlaceNotFound => NotFound(body),
            StockCountErrors.NotFound => NotFound(body),
            StockCountErrors.Decided => Conflict(body),
            StockCountErrors.SelfApproval => StatusCode(StatusCodes.Status403Forbidden, body),
            StockCountErrors.Negative => Conflict(body),
            _ => BadRequest(body),
        };
    }
}
