// C3 master export - one endpoint:
//   GET /api/catalog/export/master -> text/csv, one row per product variant.
// [RequireManager]; BOM-prefixed so Excel detects UTF-8.
// Same shape as CatalogImportController (POST) and ProductsController (GET).

using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Catalog.Export;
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
    /// Download the full catalog master as a CSV. One row per active product variant.
    /// Column order matches the import CSV (snake_case) so the file round-trips.
    /// Formula-injection is neutralized (leading = + - @ \t \r prefixed with ').
    /// </summary>
    [HttpGet("master")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> DownloadMaster()
    {
        var result = await _mediator.Send(new ExportMasterCsv_Query());
        if (!result.IsSuccess || result.Data is null)
            return BadRequest(new { error = result.Error, code = result.Code });

        var bytes = CsvEscaper.ToUtf8WithBom(result.Data);
        var fileName = $"catalog-master-export-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        // The third parameter supplies the name; use explicit Content-Disposition for compatibility.
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }
}