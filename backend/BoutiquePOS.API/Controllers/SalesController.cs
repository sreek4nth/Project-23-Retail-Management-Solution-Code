using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Billing.CompleteSale;
using BoutiquePOS.Application.Features.Billing.GetSaleById;
using BoutiquePOS.Application.Features.Billing.NextInvoiceNumber;
using BoutiquePOS.Application.Features.Billing.VoidSale;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/sales")]
[Authorize]
public class SalesController : ControllerBase
{
    private readonly IMediator _mediator;

    public SalesController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Completes a sale: validates stock and payment, persists Sale/SaleItems/Payment/Invoice,
    /// and deducts inventory — all in one atomic transaction.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    [RecordOperation(OperationJournal.Sale)] // W2 slice 7
    public async Task<IActionResult> CompleteSale(CompleteSale_Command command, CancellationToken cancellationToken)
    {
        // C1 (ADR-002, proposed): the operation key comes from the header only. A header that
        // is present but empty or malformed is rejected by the validator (HTTP 400).
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;

        var result = await _mediator.Send(command, cancellationToken);

        if (!result.IsSuccess)
        {
            if (result.Code == "operation_key_conflict")
                return Conflict(new { error = result.Error, code = result.Code });

            // C4 final run, G-05: a cashier attempting a credit sale is a permission failure.
            if (result.Code == "credit_sale_forbidden")
                return StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code });

            return BadRequest(new { error = result.Error, code = result.Code });
        }

        if (result.Data is { IsReplay: true })
            Response.Headers["Idempotent-Replayed"] = "true";

        return Ok(result.Data);
    }

    /// <summary>
    /// ENH-16: the number the next saved bill would get now (read only, nothing reserved). The counter shows it
    /// as "next"; the bill gets its real number when it is saved.
    /// </summary>
    [HttpGet("next-invoice-number")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetNextInvoiceNumber(CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new GetNextInvoiceNumber_Query(), cancellationToken);
        return Ok(result.Data);
    }

    [HttpGet("{id}")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new GetSaleById_Query { SaleId = id }, cancellationToken);

        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });

        return Ok(result.Data);
    }

    /// <summary>
    /// C2 (Item 2): look up whether a given idempotency key was resolved.
    /// Returns:
    ///   200 with stored response — operation committed; safe to acknowledge
    ///   404 — key was never seen; safe to retry fresh
    ///   409 with code "operation_key_pending" — claimed but unresolved; retry is unsafe
    /// </summary>
    [HttpGet("by-idempotency-key/{key}")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetByOperationKey(string key, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new GetSaleByOperationKey_Query { OperationKey = key }, cancellationToken);
        if (!result.IsSuccess)
        {
            if (result.Code == "operation_key_pending")
                return Conflict(new { error = result.Error, code = result.Code });
            if (result.Code == BoutiquePOS.Application.Common.LegacyReportScope.OutsideYourShops)
                return StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code });
            return BadRequest(new { error = result.Error, code = result.Code });
        }
        if (result.Data == null)
            return NotFound(new { code = "not_seen" });
        return Ok(result.Data);
    }

    /// <summary>
    /// C4 P0-5 (DEC-06 #7): a manager approves a void with email + PIN; returns a
    /// 60-second single-use token bound to this sale, its total and the reason.
    /// </summary>
    [HttpPost("{id:guid}/void-token")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> RequestVoidToken(Guid id, RequestSaleVoidToken_Command command, CancellationToken cancellationToken)
    {
        command.SaleId = id;
        var result = await _mediator.Send(command, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    /// <summary>
    /// C4 P0-5 (DEC-06 #7): void the whole sale (allowed only while its shift is open).
    /// The authority is the manager token, so the endpoint is open to cashiers.
    /// </summary>
    [HttpPost("{id:guid}/void")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Void(Guid id, VoidSale_Command command, CancellationToken cancellationToken)
    {
        command.SaleId = id;
        var result = await _mediator.Send(command, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }
}
