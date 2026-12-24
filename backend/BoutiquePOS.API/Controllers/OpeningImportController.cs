using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.Bulk;
using BoutiquePOS.Application.Features.OpeningData;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W6-1a (W6-01; NR-23, NR-24): opening data import, owner only.
//   POST /api/opening-import/preview   dry run: status of each row and the dues per legal entity; saves nothing
//   POST /api/opening-import/commit    imports the New rows of the previewed batch (Idempotency-Key replays the receipt)
// Receipts and rejection logs are listed with the other bulk jobs (/api/bulk-jobs), for the owner.
[ApiController]
[Route("api/opening-import")]
[Authorize(Policy = PolicyNames.RequireOwner)]
public class OpeningImportController : ControllerBase
{
    private readonly IMediator _mediator;
    public OpeningImportController(IMediator mediator) => _mediator = mediator;

    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] OpeningPreview_Query query)
    {
        var result = await _mediator.Send(query);
        return result.IsSuccess ? Ok(result.Data) : Reply(result.Error, result.Code);
    }

    [HttpPost("commit")]
    [RecordOperation(OperationJournal.OpeningImport)]
    public async Task<IActionResult> Commit([FromBody] OpeningImport_Command command)
    {
        command.OperationKey = Request.Headers.TryGetValue("Idempotency-Key", out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(result.Data) : Reply(result.Error, result.Code);
    }

    private IActionResult Reply(string? error, string? code)
    {
        var body = new { error, code };
        return code switch
        {
            BulkErrors.Busy => StatusCode(StatusCodes.Status429TooManyRequests, body),
            OpeningImportErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
            OperationClaim.KeyConflict or OpeningImportErrors.StalePreview => Conflict(body),
            _ => BadRequest(body),
        };
    }
}
