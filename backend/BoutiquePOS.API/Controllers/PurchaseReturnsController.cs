using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.PurchaseReturns;
using BoutiquePOS.API.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/purchase-returns")]
[Authorize]
public class PurchaseReturnsController : ControllerBase
{
    private readonly IMediator _mediator;

    public PurchaseReturnsController(IMediator mediator) => _mediator = mediator;

    // C4 final run, G-04: what can still be returned against a goods receipt, and the
    // returns already posted against it (read model for the minimal return screen).
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet]
    public async Task<IActionResult> GetForReceipt([FromQuery] Guid goodsReceiptId)
    {
        var result = await _mediator.Send(new GetPurchaseReturnsForReceipt_Query { GoodsReceiptId = goodsReceiptId });
        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost]
    [RecordOperation(OperationJournal.PurchaseReturn)] // W2 slice 7
    public async Task<IActionResult> Post([FromBody] PostPurchaseReturn_Command command)
    {
        // C4 final run, G-04: optional retry key, same contract as sales/exchanges/supplier payments.
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
        {
            if (result.Code == "operation_key_conflict")
                return Conflict(new { error = result.Error, code = result.Code });
            if (result.Code == "forbidden")
                return StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code });
            return BadRequest(new { error = result.Error, code = result.Code });
        }
        if (result.Data!.IsReplay)
            Response.Headers["Idempotent-Replayed"] = "true";
        return Ok(result.Data);
    }
}