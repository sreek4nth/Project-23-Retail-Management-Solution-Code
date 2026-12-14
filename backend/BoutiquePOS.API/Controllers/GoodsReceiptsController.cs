using BoutiquePOS.API.Authorization;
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
    public async Task<IActionResult> Create(
        Guid purchaseOrderId,
        [FromBody] GoodsReceipt_Create_Command command,
        CancellationToken cancellationToken)
    {
        command.PurchaseOrderId = purchaseOrderId;
        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return CreatedAtAction(nameof(GetById), new { id = result.Data!.GoodsReceiptId }, result.Data);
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
