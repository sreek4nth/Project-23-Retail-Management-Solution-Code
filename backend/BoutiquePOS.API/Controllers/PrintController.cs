using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/print")]
[Authorize]
public class PrintController : ControllerBase
{
    private readonly IMediator _mediator;
    public PrintController(IMediator mediator) => _mediator = mediator;

    [HttpPost("invoice/{saleId:guid}")]
    public async Task<IActionResult> Print(Guid saleId, CancellationToken ct)
    {
        var result = await _mediator.Send(
            new BoutiquePOS.Application.Features.Printing.PrintInvoice.PrintInvoice_Command
            {
                SaleId        = saleId,
                ReceiptFormat = "Thermal"
            }, ct);

        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPost("reprint/{saleId:guid}")]
    public async Task<IActionResult> Reprint(Guid saleId, CancellationToken ct)
    {
        var result = await _mediator.Send(
            new BoutiquePOS.Application.Features.Printing.PrintInvoice.PrintInvoice_Command
            {
                SaleId        = saleId,
                ReceiptFormat = "Thermal"
            }, ct);

        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpGet("history/{saleId:guid}")]
    public async Task<IActionResult> GetHistory(Guid saleId, CancellationToken ct)
    {
        var result = await _mediator.Send(
            new BoutiquePOS.Application.Features.Printing.GetHistory.GetPrintHistory_Query
            {
                SaleId = saleId
            }, ct);

        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }
}