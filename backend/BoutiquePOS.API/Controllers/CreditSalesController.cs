using BoutiquePOS.Application.Features.CreditSales.CheckCreditSale;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/credit-sales")]
[Authorize]
public class CreditSalesController : ControllerBase
{
    private readonly IMediator _mediator;

    public CreditSalesController(IMediator mediator)
    {
        _mediator = mediator;
    }

    // POST /api/credit-sales/check
    // Read-only pre-flight: can this customer put the given amount on credit?
    [HttpPost("check")]
    public async Task<IActionResult> Check(
        [FromBody] CheckCreditSale_Query query,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(query, ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }
}