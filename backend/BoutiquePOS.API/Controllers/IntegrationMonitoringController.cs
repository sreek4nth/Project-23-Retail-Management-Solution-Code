using BoutiquePOS.Application.Features.Integrations.ErrorLogs.GetAll;
using BoutiquePOS.Application.Features.Integrations.ErrorLogs.Retry;
using BoutiquePOS.Application.Features.Integrations.SyncLogs.GetAll;
using BoutiquePOS.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/integrations")]
[Authorize(Policy = "RequireManager")]
public class IntegrationMonitoringController : ControllerBase
{
    private readonly IMediator _mediator;

    public IntegrationMonitoringController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("sync-logs")]
    public async Task<IActionResult> GetSyncLogs(
        [FromQuery] Guid? providerId, [FromQuery] SyncType? syncType, [FromQuery] SyncStatus? status, CancellationToken ct)
    {
        var result = await _mediator.Send(new SyncLogs_GetAll_Query(providerId, syncType, status), ct);
        return Ok(result);
    }

    [HttpGet("error-logs")]
    public async Task<IActionResult> GetErrorLogs(
        [FromQuery] Guid? providerId, [FromQuery] bool? isRetryable, [FromQuery] bool includeResolved = false, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ErrorLogs_GetAll_Query(providerId, isRetryable, includeResolved), ct);
        return Ok(result);
    }

    [HttpPost("error-logs/{id:guid}/retry")]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> Retry(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new ErrorLogs_Retry_Command(id), ct);
        return Ok(result);
    }
}
