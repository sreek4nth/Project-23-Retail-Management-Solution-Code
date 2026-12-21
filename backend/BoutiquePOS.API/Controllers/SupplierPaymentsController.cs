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
}