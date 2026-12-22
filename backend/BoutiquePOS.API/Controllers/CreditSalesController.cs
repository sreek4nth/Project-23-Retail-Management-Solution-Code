using BoutiquePOS.Application.Features.CreditSales.CheckCreditSale;
using BoutiquePOS.Application.Features.Approvals.RequestCreditLimitToken;
using BoutiquePOS.API.Authorization;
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

    // W4 slice 7 (CTL-07, CTL-09): a second owner/manager approves (PIN) a credit sale above the customer's limit.
    // The token is bound to this user, customer, credit amount, balance after the sale and limit.
    [HttpPost("approval-token")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> ApprovalToken([FromBody] RequestCreditLimitToken_Command command, CancellationToken ct = default)
    {
        var result = await _mediator.Send(command, ct);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error, code = result.Code });
    }
}