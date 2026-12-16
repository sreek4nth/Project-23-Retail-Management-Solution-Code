using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Organization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

/// <summary>
/// W1 NR-01: organisation scope (legal entities, shops, godowns, counters).
/// Writes: owner only. Reads: owner or manager. Per-shop grants arrive in W1 slice 2b.
/// </summary>
[ApiController]
[Route("api/organization")]
[Authorize]
public class OrganizationController : ControllerBase
{
    private readonly IMediator _mediator;

    public OrganizationController(IMediator mediator) => _mediator = mediator;

    [HttpGet("structure")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> GetStructure([FromQuery] bool includeInactive = false)
    {
        var result = await _mediator.Send(new GetOrganizationStructure_Query { IncludeInactive = includeInactive });
        return Ok(result.Data);
    }

    [HttpPost("legal-entities")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public Task<IActionResult> CreateLegalEntity([FromBody] CreateLegalEntity_Command command) => Send(command);

    [HttpPost("shops")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public Task<IActionResult> CreateShop([FromBody] CreateShop_Command command) => Send(command);

    [HttpPost("shops/{shopId:guid}/godowns")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public Task<IActionResult> CreateGodown(Guid shopId, [FromBody] CreateShopLocation_Command command)
    {
        command.ShopId = shopId;
        command.Kind = ShopLocationKind.Godown;
        return Send(command);
    }

    [HttpPost("shops/{shopId:guid}/counters")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public Task<IActionResult> CreateCounter(Guid shopId, [FromBody] CreateShopLocation_Command command)
    {
        command.ShopId = shopId;
        command.Kind = ShopLocationKind.Counter;
        return Send(command);
    }

    private async Task<IActionResult> Send(MediatR.IRequest<BoutiquePOS.Application.Common.Result<OrganizationItem_Response>> request)
    {
        var result = await _mediator.Send(request);
        if (result.IsSuccess)
            return StatusCode(StatusCodes.Status201Created, result.Data);
        return result.Code switch
        {
            "NOT_FOUND" => NotFound(new { error = result.Error }),
            "DUPLICATE" => Conflict(new { error = result.Error }),
            _ => BadRequest(new { error = result.Error }),
        };
    }
}