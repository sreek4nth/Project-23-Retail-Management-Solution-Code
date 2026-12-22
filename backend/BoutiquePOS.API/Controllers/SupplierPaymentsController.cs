using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.SupplierPayments;
using BoutiquePOS.API.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/supplier-payments")]
[Authorize]
public class SupplierPaymentsController : ControllerBase
{
    private readonly IMediator _mediator;

    public SupplierPaymentsController(IMediator mediator) => _mediator = mediator;

    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost]
    [RecordOperation(OperationJournal.SupplierPayment)] // W2 slice 7
    public async Task<IActionResult> Record([FromBody] RecordSupplierPayment_Command command)
    {
        // C4 final run (G-11): operation key from the header only, same convention as
        // SalesController.CompleteSale and ReturnsController.ProcessExchange.
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;

        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
        {
            if (result.Code == "operation_key_conflict")
                return Conflict(new { error = result.Error, code = result.Code });
            return BadRequest(new { error = result.Error, code = result.Code });
        }

        if (result.Data is { IsReplay: true })
            Response.Headers["Idempotent-Replayed"] = "true";

        return Ok(result.Data);
    }

    // W4 slice 3: payments made to a supplier, with the bills each one paid.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("supplier/{supplierId:guid}")]
    public async Task<IActionResult> List(Guid supplierId)
    {
        var result = await _mediator.Send(new GetSupplierPayments_Query { SupplierId = supplierId });
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    // W4 slice 3: the supplier's bills still open in the books of a shop (the current shop, else the main shop).
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("supplier/{supplierId:guid}/open-bills")]
    public async Task<IActionResult> OpenBills(Guid supplierId, [FromQuery] Guid? shopId)
    {
        var result = await _mediator.Send(new GetSupplierOpenBills_Query { SupplierId = supplierId, ShopId = shopId });
        if (result.IsSuccess) return Ok(result.Data);
        return result.Code == SupplierPaymentErrors.NotFound ? NotFound(new { error = result.Error }) : BadRequest(new { error = result.Error, code = result.Code });
    }

    // W4 slice 3 (G-19): reverse a non-cash supplier payment once, with a reason.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("{id:guid}/reverse")]
    public async Task<IActionResult> Reverse(Guid id, [FromBody] ReverseSupplierPaymentBody body)
    {
        var result = await _mediator.Send(new ReverseSupplierPayment_Command { SupplierPaymentId = id, Reason = body.Reason ?? string.Empty });
        if (result.IsSuccess) return Ok(result.Data);
        return result.Code switch
        {
            SupplierPaymentErrors.NotFound => NotFound(new { error = result.Error, code = result.Code }),
            SupplierPaymentErrors.AlreadyReversed => Conflict(new { error = result.Error, code = result.Code }),
            _ => BadRequest(new { error = result.Error, code = result.Code }),
        };
    }

    public sealed class ReverseSupplierPaymentBody
    {
        public string? Reason { get; set; }
    }
}