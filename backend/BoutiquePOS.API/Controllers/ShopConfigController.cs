using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.ShopConfig.Get;
using BoutiquePOS.Application.Features.ShopConfig.Setup;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/shop-config")]
[Authorize]
public class ShopConfigController : ControllerBase
{
    private readonly IMediator _mediator;
    public ShopConfigController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetShopConfig_Query(), ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Setup(SetupShopConfig_Command cmd, CancellationToken ct)
    {
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPut]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Update(SetupShopConfig_Command cmd, CancellationToken ct)
    {
        var result = await _mediator.Send(cmd, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }
}