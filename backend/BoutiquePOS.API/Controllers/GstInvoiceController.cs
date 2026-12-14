using BoutiquePOS.Application.Features.GstInvoice.Get;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/gst-invoice")]
[Authorize]
public class GstInvoiceController : ControllerBase
{
    private readonly IMediator _mediator;
    public GstInvoiceController(IMediator mediator) => _mediator = mediator;

    [HttpGet("{saleId:guid}")]
    public async Task<IActionResult> GetGstInvoice(Guid saleId, CancellationToken ct)
    {
        var result = await _mediator.Send(
            new GetGstInvoice_Query { SaleId = saleId }, ct);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }
}