using BoutiquePOS.Application.Features.AuditLog.GetLogs;
using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/audit-log")]
// W1 slice 8a: Owner/Manager only (the menu already showed it only to them; the API allowed every role).
// The log holds login events with IP addresses, price overrides and approvals.
[Authorize(Policy = BoutiquePOS.API.Authorization.PolicyNames.RequireManager)]
public class AuditLogController : ControllerBase
{
    private readonly IMediator _mediator;
    public AuditLogController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> GetLogs(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        [FromQuery] AuditAction? action = null,
        [FromQuery] string? entityType = null,   // Phase 9
        [FromQuery] Guid? entityId = null,       // Phase 9
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetAuditLogs_Query
        {
            Page       = page,
            PageSize   = Math.Min(pageSize, 100),
            FromDate   = fromDate,
            ToDate     = toDate,
            Action     = action,
            EntityType = entityType,
            EntityId   = entityId,
        }, ct);

        if (!result.IsSuccess)
            return result.Code == BoutiquePOS.Application.Common.LegacyReportScope.OutsideYourShops ? StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error, code = result.Code }) : BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }
}