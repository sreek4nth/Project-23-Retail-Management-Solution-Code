using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.GoodsReceipts.Create;
using BoutiquePOS.Application.Features.Purchasing;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W3 slice 2 (NR-11; check W3-01): direct purchase - stock and supplier bill in one posting.
[ApiController]
[Route("api/direct-purchases")]
[Authorize(Policy = PolicyNames.OwnerOrManager)]
public class DirectPurchasesController : ControllerBase
{
    private readonly IMediator _mediator;

    public DirectPurchasesController(IMediator mediator) => _mediator = mediator;

    [HttpPost]
    [RecordOperation(OperationJournal.DirectPurchase)]
    public async Task<IActionResult> Post([FromBody] PostDirectPurchase_Command command, CancellationToken ct)
    {
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;
        var result = await _mediator.Send(command, ct);
        if (result.IsSuccess)
        {
            if (result.Data!.IsReplay)
                Response.Headers["Idempotent-Replayed"] = "true";
            return Ok(result.Data);
        }
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            GoodsReceiptErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
            DirectPurchaseErrors.KeyConflict => Conflict(body),
            DirectPurchaseErrors.Duplicate => Conflict(body),
            DirectPurchaseErrors.NotFound or GoodsReceiptErrors.PlaceNotFound => NotFound(body),
            _ => BadRequest(body),
        };
    }
}
