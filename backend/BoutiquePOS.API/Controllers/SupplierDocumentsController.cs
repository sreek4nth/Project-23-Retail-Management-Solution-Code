using BoutiquePOS.API.Authorization;
using BoutiquePOS.API.Filters;
using BoutiquePOS.Application.Common.Operations;
using BoutiquePOS.Application.Features.SupplierDocuments;
using BoutiquePOS.Domain.Entities.Documents;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W3 slice 5 (NR-13, NR-24; check W3-03): supplier documents taken in for review. Owner/manager only.
// Nothing here changes stock or money except POST {id}/post, which needs an approved, unchanged draft.
[ApiController]
[Route("api/supplier-documents")]
[Authorize(Policy = PolicyNames.OwnerOrManager)]
public class SupplierDocumentsController : ControllerBase
{
    private const long HardUploadLimit = 21L * 1024 * 1024;   // the setting (max 20 MB) is checked in the handler
    private readonly IMediator _mediator;

    public SupplierDocumentsController(IMediator mediator) => _mediator = mediator;

    public sealed class DraftBody
    {
        public int ExpectedVersion { get; set; }
        public SupplierDocumentDraft Draft { get; set; } = new();
    }

    public sealed class VersionBody { public int Version { get; set; } }
    public sealed class ReasonBody { public string Reason { get; set; } = string.Empty; }

    [HttpPost]
    [RequestSizeLimit(HardUploadLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = HardUploadLimit)]
    public async Task<IActionResult> TakeIn(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { error = "Choose a file.", code = SupplierDocumentErrors.Invalid });
        if (file.Length > HardUploadLimit)
            return BadRequest(new { error = "The file is too large.", code = SupplierDocumentErrors.TooLarge });
        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        return Answer(await _mediator.Send(new TakeInSupplierDocument_Command { FileName = file.FileName, Content = buffer.ToArray() }, ct));
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] SupplierDocumentStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ListSupplierDocuments_Query { Status = status, Page = page, PageSize = pageSize }, ct);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        Answer(await _mediator.Send(new GetSupplierDocument_Query { DocumentId = id }, ct));

    // W3 slice 8: review workspace figures for the saved draft (matching, quantities, totals, costing preview).
    [HttpGet("{id:guid}/review")]
    public async Task<IActionResult> Review(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetSupplierDocumentReview_Query { DocumentId = id }, ct);
        return result.IsSuccess ? Ok(result.Data) : NotFound(new { error = result.Error, code = result.Code });
    }

    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> GetFile(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetSupplierDocumentFile_Query { DocumentId = id }, ct);
        if (!result.IsSuccess) return NotFound(new { error = result.Error, code = result.Code });
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        return File(result.Data.Content, result.Data.ContentType);
    }

    [HttpPut("{id:guid}/draft")]
    public async Task<IActionResult> SaveDraft(Guid id, [FromBody] DraftBody body, CancellationToken ct) =>
        Answer(await _mediator.Send(new SaveSupplierDocumentDraft_Command { DocumentId = id, ExpectedVersion = body.ExpectedVersion, Draft = body.Draft }, ct));

    [HttpPost("{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, [FromBody] VersionBody body, CancellationToken ct) =>
        Answer(await _mediator.Send(new ApproveSupplierDocument_Command { DocumentId = id, Version = body.Version }, ct));

    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, [FromBody] ReasonBody body, CancellationToken ct) =>
        Answer(await _mediator.Send(new RejectSupplierDocument_Command { DocumentId = id, Reason = body.Reason }, ct));

    // W3 slice 6: read the PDF text with a template (or the one whose match text is in the file).
    public sealed class ReadBody { public Guid? TemplateId { get; set; } }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id, [FromBody] ReadBody body, CancellationToken ct) =>
        Answer(await _mediator.Send(new ReadSupplierDocument_Command { DocumentId = id, TemplateId = body.TemplateId }, ct));

    [HttpPost("{id:guid}/post")]
    [RecordOperation(OperationJournal.SupplierDocumentPost)]
    public async Task<IActionResult> Post(Guid id, CancellationToken ct) =>
        Answer(await _mediator.Send(new PostSupplierDocument_Command { DocumentId = id }, ct));

    private IActionResult Answer(BoutiquePOS.Application.Common.Result<SupplierDocument_Response> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            SupplierDocumentErrors.NotFound or TemplateErrors.NotFound => NotFound(body),
            TemplateErrors.NothingToRead => UnprocessableEntity(body),
            SupplierDocumentErrors.TooLarge => StatusCode(StatusCodes.Status413PayloadTooLarge, body),
            SupplierDocumentErrors.StaleVersion or SupplierDocumentErrors.AlreadyPosted or SupplierDocumentErrors.Rejected
                or SupplierDocumentErrors.NotApproved => Conflict(body),
            "stock_forbidden" => StatusCode(StatusCodes.Status403Forbidden, body),
            "duplicate_bill" => Conflict(body),
            _ => BadRequest(body),
        };
    }
}
