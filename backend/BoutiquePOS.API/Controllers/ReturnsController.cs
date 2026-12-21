using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Approvals.RequestReturnLimitToken;
using BoutiquePOS.Application.Features.Returns.GetReturnById;
using BoutiquePOS.Application.Features.Returns.GetReturnQuote;
using BoutiquePOS.Application.Features.Returns.SettleReturnRefunds;
using BoutiquePOS.Application.Features.Returns.GetReturnHistory;
using BoutiquePOS.Application.Features.Returns.GetReturnableSaleItems;
using BoutiquePOS.Application.Features.Returns.ProcessExchange;
using BoutiquePOS.Application.Features.Returns.ProcessReturn;
using BoutiquePOS.Application.Features.Returns.RecordRefund;
using BoutiquePOS.Application.Features.Returns.SettleRefund;
using BoutiquePOS.Application.Features.Returns.ResolveUnknownRefund;
using BoutiquePOS.Application.Features.Returns.ConfirmUpiRefund;
using BoutiquePOS.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

/// <summary>
/// Phase 5 — Returns, Exchanges, and Refund Recording.
/// Phase 7 — added invoice-number lookup for receipt reprint flow.
/// All endpoints are tenant-isolated via ITenantContext (resolved from JWT).
/// No tenantId is accepted in the request body or URL.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ReturnsController : ControllerBase
{
    private readonly IMediator _mediator;

    public ReturnsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns all sale items eligible for return against a completed invoice,
    /// including already-returned quantities so the UI can show remaining returnableQty.
    /// </summary>
    [HttpGet("invoice/{saleId:guid}/items")]
    [Authorize(Policy = "RequireCashier")]
    public async Task<IActionResult> GetReturnableItems(Guid saleId, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new GetReturnableSaleItems_Query { SaleId = saleId },
            cancellationToken);

        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    /// <summary>
    /// Lookup returnable items by invoice number, e.g. INV/26-27/0004.
    /// Cashiers can search by invoice number instead of UUID. Taken as a query
    /// parameter (not a route segment) because real invoice numbers contain
    /// '/' (financial-year component) - a route segment either rejects an
    /// encoded slash outright or, once decoded, no longer matches the route
    /// template, so every real invoice number 404'd here before this fix.
    /// </summary>
    [HttpGet("by-invoice-number/items")]
    [Authorize(Policy = "RequireCashier")]
    public async Task<IActionResult> GetReturnableItemsByInvoiceNumber(
        [FromQuery] string invoiceNumber,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new GetReturnableSaleItems_Query { InvoiceNumber = invoiceNumber },
            cancellationToken);

        return result.IsSuccess ? Ok(result.Data) : NotFound(result.Error);
    }

    /// <summary>
    /// Processes a standard return (no replacement item).
    /// Creates SaleReturn + SaleReturnItems, reverses inventory, writes InventoryLedger
    /// and ReturnLedger rows. Original Sale and SaleItem records are never modified.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = "RequireCashier")]
    [RecordOperation(OperationJournal.Return)] // W2 slice 7
    public async Task<IActionResult> ProcessReturn(
        [FromBody] ProcessReturn_Command command,
        CancellationToken cancellationToken)
    {
        // W2 slice 2b (GAP-W2-003): same convention as sales and exchanges - the operation key
        // comes from the Idempotency-Key header only, and a return now requires one.
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;

        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess)
        {
            if (result.Code == "operation_key_conflict")
                return Conflict(new { error = result.Error, code = result.Code });
            return BadRequest(new { error = result.Error, code = result.Code });
        }

        if (result.Data is { IsReplay: true })
            Response.Headers["Idempotent-Replayed"] = "true";

        return CreatedAtAction(nameof(GetReturnById), new { id = result.Data!.SaleReturnId }, result.Data);
    }

    /// <summary>
    /// Processes an exchange: returns one or more items and issues a replacement variant.
    /// Both the return-side and issue-side inventory movements are written atomically.
    /// </summary>
    [HttpPost("exchange")]
    [Authorize(Policy = "RequireCashier")]
    [RecordOperation(OperationJournal.Exchange)] // W2 slice 7
    public async Task<IActionResult> ProcessExchange(
        [FromBody] ProcessExchange_Command command,
        CancellationToken cancellationToken)
    {
        // C4 A03 (2026-12-04): same convention as SalesController.CompleteSale - the
        // operation key comes from the header only. Optional for now (validator does
        // not require it), so omitting the header is unaffected.
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null;

        var result = await _mediator.Send(command, cancellationToken);

        if (!result.IsSuccess)
        {
            if (result.Code == "operation_key_conflict")
                return Conflict(new { error = result.Error, code = result.Code });

            return BadRequest(new { error = result.Error, code = result.Code });
        }

        if (result.Data is { IsReplay: true })
            Response.Headers["Idempotent-Replayed"] = "true";

        return CreatedAtAction(nameof(GetReturnById), new { id = result.Data!.SaleReturnId }, result.Data);
    }

    /// <summary>
    /// Records a refund (Cash / UPI / StoreCredit) against an approved SaleReturn.
    /// Exactly one refund per return is permitted. Updates SaleReturn.Status to Refunded.
    /// </summary>
    [HttpPost("{returnId:guid}/refund")]
    [Authorize(Policy = "RequireCashier")]
    public async Task<IActionResult> RecordRefund(
        Guid returnId,
        [FromBody] RecordRefund_Command command,
        CancellationToken cancellationToken)
    {
        command.SaleReturnId = returnId;
        // C4: per-reservation refunds are recorded only by settle/resolve after the
        // reservation state transition. Never accept a reservation id from the body.
        command.RefundReservationId = null;
        var result = await _mediator.Send(command, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    /// <summary>
    /// C4 Phase B - settles a single RefundReservation: transitions
    /// Pending/Unknown -> Settled, then records the refund via RecordRefund.
    /// The transition and the refund commit atomically. See ADR 002 Amendment 1.
    /// </summary>
    [HttpPost("settle-refund")]
    [Authorize(Policy = "RequireCashier")]
    public async Task<IActionResult> SettleRefund(
        [FromBody] SettleRefund_Command command,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    /// <summary>
    /// C4 Phase B - manually resolves an Unknown reservation to Settled or Failed.
    /// Settled records a RefundTransaction via RecordRefund; Failed records none.
    /// See ADR 002 Amendment 2.
    /// </summary>
    // C4 P0-5: resolving an Unknown refund decides whether money already left the
    // till - a correction, so manager/owner only.
    [HttpPost("resolve-refund")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> ResolveUnknownRefund(
        [FromBody] ResolveUnknownRefund_Command command,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    /// <summary>
    /// C4 P1-E: a manager verifies (outside this system) that a PendingConfirmation
    /// UPI refund actually reached the customer, and records the outcome. Does not
    /// touch RefundReservation.State - only RefundTransaction.ConfirmationStatus.
    /// A reference number alone is never treated as proof of payment; this is the
    /// explicit verification step. Manager/owner only, same as resolve-refund.
    /// </summary>
    [HttpPost("confirm-upi-refund")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> ConfirmUpiRefund(
        [FromBody] ConfirmUpiRefund_Command command,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    /// <summary>
    /// Full detail view of a single return: items, exchange (if any), refund (if any),
    /// and every ReturnLedger entry written by this return.
    /// </summary>
    /// <summary>C4: server-computed refund preview (per line + total, approval needed?).</summary>
    [HttpPost("quote")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetReturnQuote(
        [FromBody] GetReturnQuote_Query query,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(query, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    /// <summary>C4 P0-5: manager PIN approval for a cashier return above the limit.</summary>
    [HttpPost("approval-token")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> RequestReturnLimitToken(
        [FromBody] RequestReturnLimitToken_Command command,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    /// <summary>C4 P0-3: settle every Pending reservation on a return, each for its reserved amount.</summary>
    [HttpPost("{returnId:guid}/settle")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> SettleReturnRefunds(
        Guid returnId,
        [FromBody] SettleReturnRefunds_Command command,
        CancellationToken cancellationToken)
    {
        command.SaleReturnId = returnId;
        var result = await _mediator.Send(command, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "RequireCashier")]
    public async Task<IActionResult> GetReturnById(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new GetReturnById_Query { ReturnId = id }, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : NotFound(result.Error);
    }

    /// <summary>
    /// Paginated return history for the tenant.
    /// Optional filters: fromDate, toDate, invoiceNumber, status.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = "RequireCashier")]
    public async Task<IActionResult> GetReturnHistory(
        [FromQuery] DateTime? fromDate,
        [FromQuery] DateTime? toDate,
        [FromQuery] string? invoiceNumber,
        [FromQuery] ReturnStatus? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var query = new GetReturnHistory_Query
        {
            FromDate      = fromDate,
            ToDate        = toDate,
            InvoiceNumber = invoiceNumber,
            Status        = status,
            Page          = page,
            PageSize      = pageSize
        };
        var result = await _mediator.Send(query, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }
}
