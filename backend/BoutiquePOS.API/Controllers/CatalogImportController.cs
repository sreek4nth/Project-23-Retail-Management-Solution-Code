using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Bulk;
using BoutiquePOS.Application.Features.Catalog.Import;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/catalog/import")]
[Authorize]
public class CatalogImportController : ControllerBase
{
    private readonly IMediator _mediator;

    public CatalogImportController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Validate import rows without writing anything. Returns per-row status
    /// (valid / invalid / duplicate-in-file / duplicate-in-db) plus a batch hash
    /// for the subsequent commit call.
    /// </summary>
    [HttpPost("preview")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Preview([FromBody] ImportPreview_Query query)
    {
        var result = await _mediator.Send(query);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }

    /// <summary>
    /// W5 slice 4 (W5-04): commit a previewed batch as a bulk job. The answer is the C3 commit result plus the job
    /// receipt (jobId, duration, rejected rows). Optional Idempotency-Key: sent again, the first receipt is returned.
    /// 429 when another import or export is running (billing is never blocked by it).
    /// </summary>
    [HttpPost("commit")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    [RecordOperation(OperationJournal.CatalogImport)]
    public async Task<IActionResult> Commit([FromBody] RunCatalogImport_Command command)
    {
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
        var result = await _mediator.Send(command);
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            BulkErrors.Busy => StatusCode(StatusCodes.Status429TooManyRequests, body),
            BulkErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
            OperationClaim.KeyConflict => Conflict(body),
            _ => BadRequest(body),
        };
    }
}
