using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Reconciliation.Daily;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/reconciliation")]
[Authorize]
public class ReconciliationController : ControllerBase
{
    private readonly IMediator _mediator;

    public ReconciliationController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("daily")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetDailyReconciliation(
        [FromQuery] DateOnly businessDate,
        [FromQuery] Guid storeId,
        CancellationToken ct)
    {
        var query = new GetDailyReconciliation_Query
        {
            BusinessDate = businessDate,
            StoreId = storeId,
        };

        var result = await _mediator.Send(query, ct);
        if (!result.IsSuccess)
            return result.Code == BoutiquePOS.Application.Common.LegacyReportScope.OutsideYourShops ? StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code }) : BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }
}
