using BoutiquePOS.Application.Features.Integrations.Notifications.GetQueue;
using BoutiquePOS.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize(Policy = "RequireManager")]
public class NotificationsController : ControllerBase
{
    private readonly IMediator _mediator;

    public NotificationsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("queue")]
    public async Task<IActionResult> GetQueue([FromQuery] NotificationStatus? status, CancellationToken ct)
    {
        var result = await _mediator.Send(new Notifications_GetQueue_Query(status), ct);
        return Ok(result);
    }
}
