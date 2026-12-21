using BoutiquePOS.Application.Features.SupplierBills;
using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/supplier-bills")]
[Authorize]
public class SupplierBillsController : ControllerBase
{
    private readonly IMediator _mediator;

    public SupplierBillsController(IMediator mediator) => _mediator = mediator;

    // GET /api/supplier-bills?supplierId={id}
    // C4 final run (G-08): read-only list so a Disputed bill can be found and resolved again.
    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet]
    public async Task<IActionResult> GetForSupplier([FromQuery] Guid supplierId)
    {
        var result = await _mediator.Send(new GetSupplierBills_Query { SupplierId = supplierId });
        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    // W3 slice 3: costing worksheet of one bill (cost parts, frozen allocation, payable check).
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("{id:guid}/costing")]
    public async Task<IActionResult> Costing(Guid id)
    {
        var result = await _mediator.Send(new GetSupplierBillCosting_Query { SupplierBillId = id });
        return result.IsSuccess ? Ok(result.Data) : NotFound(new { error = result.Error });
    }

    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost]
    [RecordOperation(OperationJournal.SupplierBill)] // W3 slice 2 journal (when a key is sent)
    public async Task<IActionResult> PostBill([FromBody] PostSupplierBill_Command command)
    {
        // W3 slice 2: optional Idempotency-Key; a retry with it replays the first result.
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
        {
            var body = new { error = result.Error, code = result.Code };
            return result.Code == PostSupplierBill_Handler.KeyConflictCode ? Conflict(body) : BadRequest(body);
        }
        if (result.Data!.IsReplay)
            Response.Headers["Idempotent-Replayed"] = "true";
        return Ok(result.Data);
    }

    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("issue-discrepancy-token")]
    public async Task<IActionResult> IssueDiscrepancyToken(
        [FromBody] IssueSupplierBillDiscrepancyToken_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }

    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("approve-discrepancy")]
    public async Task<IActionResult> ApproveDiscrepancy(
        [FromBody] ApproveSupplierBillDiscrepancy_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }
}