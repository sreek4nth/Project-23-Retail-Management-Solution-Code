using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Reports.Business;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W5 slice 2 (W5-02; NR-20; ADM-14, OPS-17): business reports with shop / legal entity / whole-group scope.
// Owner or manager (a manager sees only granted shops). Read-only; every answer states its scope and date basis.
//   GET /api/business-reports/summary    ?scope=Shop|Entity|Group&shopId&legalEntityId&from&to&period=day|month
//   GET /api/business-reports/items      ...&dimension=brand|category|product&sortBy=quantity|value|margin&top
//   GET /api/business-reports/purchases  ...&top
//   GET /api/business-reports/stock      ?scope..&dimension=place|brand|category&top   (stock as of now)
//   GET /api/business-reports/documents  ...&kind=sales|returns|purchases&brandId&categoryId&productId&supplierId&page
[ApiController]
[Authorize(Policy = PolicyNames.OwnerOrManager)]
[Route("api/business-reports")]
public class BusinessReportsController : ControllerBase
{
    private readonly IMediator _mediator;
    public BusinessReportsController(IMediator mediator) => _mediator = mediator;

    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] GetBusinessSummary_Query query) => Reply(await _mediator.Send(query));

    [HttpGet("items")]
    public async Task<IActionResult> Items([FromQuery] GetItemReport_Query query) => Reply(await _mediator.Send(query));

    [HttpGet("purchases")]
    public async Task<IActionResult> Purchases([FromQuery] GetPurchaseReport_Query query) => Reply(await _mediator.Send(query));

    [HttpGet("stock")]
    public async Task<IActionResult> Stock([FromQuery] GetStockReport_Query query) => Reply(await _mediator.Send(query));

    [HttpGet("documents")]
    public async Task<IActionResult> Documents([FromQuery] GetReportDocuments_Query query) => Reply(await _mediator.Send(query));

    private IActionResult Reply<T>(Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code == BusinessReportErrors.Forbidden
            ? StatusCode(StatusCodes.Status403Forbidden, body)
            : BadRequest(body);
    }
}
