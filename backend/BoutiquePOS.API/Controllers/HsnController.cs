using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.HsnManagement.Create;
using BoutiquePOS.Application.Features.HsnManagement.GetAll;
using BoutiquePOS.Application.Features.HsnManagement.MapToVariant;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/hsn")]
[Authorize]
public class HsnController : ControllerBase
{
    private readonly IMediator _mediator;
    public HsnController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var result = await _mediator.Send(new HsnCode_GetAll_Query(), ct);
        return Ok(result.Data);
    }

    // W6-0a (GAP-W6-001, cross-track F-79): adding a tax code or changing an item's tax is a manager / owner action
    // on the server, not only hidden in the menu.
    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Create(HsnCode_Create_Command command, CancellationToken ct)
    {
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPost("map-variant")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> MapToVariant(
        ProductTaxMapping_Set_Command command, CancellationToken ct)
    {
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpGet("variant/{variantId:guid}")]
    public async Task<IActionResult> GetVariantMapping(Guid variantId, CancellationToken ct)
    {
        var result = await _mediator.Send(
            new GetVariantMapping_Query { ProductVariantId = variantId }, ct);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }
}