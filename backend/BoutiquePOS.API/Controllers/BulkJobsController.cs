using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Bulk;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W5 slice 4 (W5-04; NR-24): receipts of catalog import / export jobs (owner or manager).
//   GET /api/bulk-jobs?take=50                 latest jobs
//   GET /api/bulk-jobs/{id}                    one job with its rejection log
//   GET /api/bulk-jobs/{id}/rejections         the rejection log as a safe CSV
[ApiController]
[Authorize(Policy = PolicyNames.OwnerOrManager)]
[Route("api/bulk-jobs")]
public class BulkJobsController : ControllerBase
{
    private readonly IMediator _mediator;
    public BulkJobsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int take = 50) => Reply(await _mediator.Send(new ListBulkJobs_Query { Take = take }));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id) => Reply(await _mediator.Send(new GetBulkJob_Query { JobId = id }));

    [HttpGet("{id:guid}/rejections")]
    public async Task<IActionResult> Rejections(Guid id)
    {
        var result = await _mediator.Send(new GetBulkJob_Query { JobId = id });
        if (!result.IsSuccess || result.Data is null) return Reply(result);
        var csv = CsvEscaper.EscapeCsv(GetBulkJob_Handler.RejectionRows(result.Data));
        return File(CsvEscaper.ToUtf8WithBom(csv), "text/csv; charset=utf-8", $"rejections-{id:N}.csv");
    }

    private IActionResult Reply<T>(Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            BulkErrors.NotFound => NotFound(body),
            BulkErrors.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
            _ => BadRequest(body),
        };
    }
}
