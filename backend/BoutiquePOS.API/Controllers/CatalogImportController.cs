using BoutiquePOS.API.Authorization;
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
    /// Commit a previously-previewed batch. All rows are imported in a single
    /// transaction; already-imported rows are idempotent no-ops.
    /// </summary>
    [HttpPost("commit")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Commit([FromBody] ImportCommit_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }
}
