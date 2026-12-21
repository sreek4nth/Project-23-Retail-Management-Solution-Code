using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.GoodsReceipts.Create;
using BoutiquePOS.Application.Features.GoodsReceipts.GetAll;
using BoutiquePOS.Application.Features.GoodsReceipts.GetById;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Authorize]
public class GoodsReceiptsController : ControllerBase
{
    private readonly IMediator _mediator;

    public GoodsReceiptsController(IMediator mediator) => _mediator = mediator;

    // ── POST /api/purchase-orders/{purchaseOrderId}/goods-receipts ─────────
    [HttpPost("api/purchase-orders/{purchaseOrderId:guid}/goods-receipts")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    [RecordOperation(OperationJournal.GoodsReceipt)] // W3 slice 1 journal
    public async Task<IActionResult> Create(
        Guid purchaseOrderId,
        [FromBody] GoodsReceipt_Create_Command command,
        CancellationToken cancellationToken)
    {
        command.PurchaseOrderId = purchaseOrderId;
        // W3 slice 1: the key makes a retry replay the first receipt instead of adding stock again.
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;
        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess)
        {
            var body = new { error = result.Error, code = result.Code };
            return result.Code switch
            {
                GoodsReceiptErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
                GoodsReceiptErrors.KeyConflict => Conflict(body),
                GoodsReceiptErrors.NotFound or GoodsReceiptErrors.PlaceNotFound => NotFound(body),
                _ => BadRequest(body),
            };
        }
        if (result.Data!.IsReplay)
            Response.Headers["Idempotent-Replayed"] = "true";
        return CreatedAtAction(nameof(GetById), new { id = result.Data.GoodsReceiptId }, result.Data);
    }

    // ── GET /api/purchase-orders/{purchaseOrderId}/goods-receipts ──────────
    [HttpGet("api/purchase-orders/{purchaseOrderId:guid}/goods-receipts")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> GetAllForPurchaseOrder(
        Guid purchaseOrderId,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new GoodsReceipt_GetAll_Query { PurchaseOrderId = purchaseOrderId }, cancellationToken);

        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error });
    }

    // ── GET /api/goods-receipts/{id} ────────────────────────────────────────
    [HttpGet("api/goods-receipts/{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new GoodsReceipt_GetById_Query { GoodsReceiptId = id }, cancellationToken);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }
}
