using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.GstConfig.Get;
using BoutiquePOS.Application.Features.GstConfig.Setup;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/gst-config")]
[Authorize]
public class GstConfigController : ControllerBase
{
    private readonly IMediator _mediator;
    public GstConfigController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetGstConfig_Query(), ct);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Setup(SetupGstConfig_Command cmd, CancellationToken ct)
    {
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPut]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Update(SetupGstConfig_Command cmd, CancellationToken ct)
    {
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }
}