using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.AuditLog.GetLogs;
using BoutiquePOS.Application.Features.PurchaseOrders.Approve;
using BoutiquePOS.Application.Features.PurchaseOrders.Cancel;
using BoutiquePOS.Application.Features.PurchaseOrders.Create;
using BoutiquePOS.Application.Features.PurchaseOrders.GetAll;
using BoutiquePOS.Application.Features.PurchaseOrders.GetById;
using BoutiquePOS.Application.Features.PurchaseOrders.Reconciliation;
using BoutiquePOS.Application.Features.PurchaseOrders.Submit;
using BoutiquePOS.Application.Features.PurchaseOrders.Update;
using BoutiquePOS.Domain.Entities.Purchasing;
using BoutiquePOS.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/purchase-orders")]
[Authorize]
public class PurchaseOrdersController : ControllerBase
{
    private readonly IMediator _mediator;

    public PurchaseOrdersController(IMediator mediator) => _mediator = mediator;

    // ── GET /api/purchase-orders ────────────────────────────────────────────
    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> GetAll(
        [FromQuery] Guid? supplierId,
        [FromQuery] PurchaseOrderStatus? status,
        [FromQuery] DateOnly? fromDate,
        [FromQuery] DateOnly? toDate,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new PurchaseOrder_GetAll_Query
        {
            SupplierId = supplierId,
            Status     = status,
            FromDate   = fromDate,
            ToDate     = toDate,
        }, cancellationToken);

        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error });
    }

    // ── GET /api/purchase-orders/{id} ───────────────────────────────────────
    [HttpGet("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new PurchaseOrder_GetById_Query { PurchaseOrderId = id }, cancellationToken);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    // ── POST /api/purchase-orders ───────────────────────────────────────────
    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Create(
        [FromBody] PurchaseOrder_Create_Command command,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return CreatedAtAction(nameof(GetById), new { id = result.Data!.PurchaseOrderId }, result.Data);
    }

    // ── PUT /api/purchase-orders/{id} ───────────────────────────────────────
    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] PurchaseOrder_Update_Command command,
        CancellationToken cancellationToken)
    {
        command.PurchaseOrderId = id;
        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // ── POST /api/purchase-orders/{id}/submit ───────────────────────────────
    [HttpPost("{id:guid}/submit")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Submit(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new PurchaseOrder_Submit_Command { PurchaseOrderId = id }, cancellationToken);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // ── POST /api/purchase-orders/{id}/approve ──────────────────────────────
    [HttpPost("{id:guid}/approve")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> Approve(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new PurchaseOrder_Approve_Command { PurchaseOrderId = id }, cancellationToken);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // ── POST /api/purchase-orders/{id}/cancel ───────────────────────────────
    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> Cancel(
        Guid id,
        [FromBody] PurchaseOrder_Cancel_Command command,
        CancellationToken cancellationToken)
    {
        command.PurchaseOrderId = id;
        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // ── GET /api/purchase-orders/{id}/reconciliation ────────────────────────
    [HttpGet("{id:guid}/reconciliation")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> GetReconciliation(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new PurchaseOrder_Reconciliation_Query { PurchaseOrderId = id }, cancellationToken);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    // ── GET /api/purchase-orders/{id}/audit-trail ───────────────────────────
    // Convenience wrapper over the shared audit log, scoped to this PO. (9.7)
    [HttpGet("{id:guid}/audit-trail")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> GetAuditTrail(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var result = await _mediator.Send(new GetAuditLogs_Query
        {
            Page       = page,
            PageSize   = Math.Min(pageSize, 100),
            EntityType = nameof(PurchaseOrder),
            EntityId   = id,
        }, cancellationToken);

        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }
}
