using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.SupplierDocuments;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W3 slice 9 (DOC-07..11, DOC-16, DOC-17; check W3-06): the optional outside reading provider.
// Settings, connection test and switching on/off: owner only. Reading a document with it: owner or
// manager, and only when it is switched on. Default OFF; no adapter is installed in this build.
[ApiController]
public class ExtractionProviderController : ControllerBase
{
    private readonly IMediator _mediator;
    public ExtractionProviderController(IMediator mediator) => _mediator = mediator;

    public sealed class EnabledBody { public bool Enabled { get; set; } }

    [HttpGet("api/extraction-provider")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Overview(CancellationToken ct) =>
        Ok((await _mediator.Send(new GetProviderOverview_Query(), ct)).Data);

    [HttpPut("api/extraction-provider")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Save([FromBody] SaveProviderSettings_Command body, CancellationToken ct) =>
        Answer(await _mediator.Send(body, ct));

    [HttpPost("api/extraction-provider/probe")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Probe(CancellationToken ct) =>
        Answer(await _mediator.Send(new ProbeProvider_Command(), ct));

    [HttpPost("api/extraction-provider/enabled")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> SetEnabled([FromBody] EnabledBody body, CancellationToken ct) =>
        Answer(await _mediator.Send(new SetProviderEnabled_Command { Enabled = body.Enabled }, ct));

    [HttpPost("api/supplier-documents/{id:guid}/provider-read")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct) =>
        Answer(await _mediator.Send(new ReadWithProvider_Command { DocumentId = id }, ct));

    private IActionResult Answer<T>(BoutiquePOS.Application.Common.Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code switch
        {
            SupplierDocumentErrors.NotFound => NotFound(body),
            ProviderErrors.StaleVersion or SupplierDocumentErrors.AlreadyPosted or SupplierDocumentErrors.Rejected => Conflict(body),
            ProviderErrors.Off or ProviderErrors.NotAllowed => StatusCode(StatusCodes.Status403Forbidden, body),
            ProviderErrors.Limit => StatusCode(StatusCodes.Status429TooManyRequests, body),
            ProviderErrors.Failed => UnprocessableEntity(body),   // a definite, logged outcome (not "check status")
            _ => BadRequest(body),
        };
    }
}
