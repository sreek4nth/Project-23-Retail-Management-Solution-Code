using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Printing.GetHistory;
using BoutiquePOS.Application.Features.Printing.PrintInvoice;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BoutiquePOS.API.Controllers;

// Printing of posted invoices. W5 slice 3 (W5-03): the same invoice is printed again as a numbered copy; only users who
// can see the bill's shop can print, reprint, see the history or share it; an optional Idempotency-Key records a print
// once; print profiles, a test print and a manual share (the user sends it; the server sends nothing).
//   POST /api/print/invoice/{saleId}   body { receiptFormat?: "Thermal"|"A4", reason? }   (Idempotency-Key optional)
//   POST /api/print/reprint/{saleId}   the same (kept for older screens)
//   GET  /api/print/history/{saleId}
//   GET  /api/print/profile?shopId&counterId
//   POST /api/print/test               body { shopId?, counterId?, format }
//   POST /api/print/share/{saleId}     body { channel: "whatsapp"|"copy" }
[ApiController]
[Route("api/print")]
[Authorize]
public class PrintController : ControllerBase
{
    private readonly IMediator _mediator;
    public PrintController(IMediator mediator) => _mediator = mediator;

    public class PrintRequest
    {
        public string? ReceiptFormat { get; set; }
        public string? Reason { get; set; }
    }

    [HttpPost("invoice/{saleId:guid}")]
    [RecordOperation(OperationJournal.InvoicePrint)]
    public Task<IActionResult> Print(Guid saleId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] PrintRequest? body, CancellationToken ct)
        => Send(saleId, body, ct);

    [HttpPost("reprint/{saleId:guid}")]
    [RecordOperation(OperationJournal.InvoicePrint)]
    public Task<IActionResult> Reprint(Guid saleId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] PrintRequest? body, CancellationToken ct)
        => Send(saleId, body, ct);

    private async Task<IActionResult> Send(Guid saleId, PrintRequest? body, CancellationToken ct)
    {
        var key = Request.Headers.TryGetValue("Idempotency-Key", out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
        return Reply(await _mediator.Send(new PrintInvoice_Command
        {
            SaleId = saleId,
            ReceiptFormat = string.IsNullOrWhiteSpace(body?.ReceiptFormat) ? "Thermal" : body!.ReceiptFormat!,
            Reason = body?.Reason,
            OperationKey = key,
        }, ct));
    }

    [HttpGet("history/{saleId:guid}")]
    public async Task<IActionResult> GetHistory(Guid saleId, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetPrintHistory_Query { SaleId = saleId }, ct);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpGet("profile")]
    public async Task<IActionResult> Profile([FromQuery] Guid? shopId, [FromQuery] Guid? counterId, CancellationToken ct)
        => Reply(await _mediator.Send(new GetPrintProfile_Query { ShopId = shopId, CounterId = counterId }, ct));

    [HttpPost("test")]
    public async Task<IActionResult> Test([FromBody] TestPrint_Command command, CancellationToken ct)
        => Reply(await _mediator.Send(command, ct));

    [HttpPost("share/{saleId:guid}")]
    public async Task<IActionResult> Share(Guid saleId, [FromBody] ShareInvoice_Command command, CancellationToken ct)
    {
        command.SaleId = saleId;
        return Reply(await _mediator.Send(command, ct));
    }

    private IActionResult Reply<T>(Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            PrintErrors.NotFound => NotFound(body),
            OperationClaim.KeyConflict => Conflict(body),
            _ => BadRequest(body),
        };
    }
}
