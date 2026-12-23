// C3 master export - one endpoint:
//   GET /api/catalog/export/master -> text/csv, one row per product variant.
// [RequireManager]; BOM-prefixed so Excel detects UTF-8.
// W5 slice 4 (W5-04): runs as a bulk job with a receipt (X-Bulk-Job-Id header); cost is left out for users who may not
// see cost; a manager's stock column covers only their shops; 429 while another import or export is running.

using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Bulk;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/catalog/export")]
[Authorize]
public class CatalogExportController : ControllerBase
{
    private readonly IMediator _mediator;

    public CatalogExportController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Download the catalog master as a CSV. One row per active product variant.
    /// Column order matches the import CSV (snake_case) so the file round-trips.
    /// Formula-injection is neutralized (leading = + - @ \t \r prefixed with ').
    /// </summary>
    [HttpGet("master")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> DownloadMaster()
    {
        var result = await _mediator.Send(new RunCatalogExport_Query());
        if (!result.IsSuccess || result.Data is null)
        {
            var body = new { error = result.Error, code = result.Code };
            return result.Code switch
            {
                BulkErrors.Busy => StatusCode(StatusCodes.Status429TooManyRequests, body),
                BulkErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
                _ => BadRequest(body),
            };
        }

        Response.Headers["X-Bulk-Job-Id"] = result.Data.JobId.ToString();
        Response.Headers["Access-Control-Expose-Headers"] = "Content-Disposition, X-Bulk-Job-Id";
        var bytes = CsvEscaper.ToUtf8WithBom(result.Data.Csv);
        var fileName = $"catalog-master-export-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }
}
