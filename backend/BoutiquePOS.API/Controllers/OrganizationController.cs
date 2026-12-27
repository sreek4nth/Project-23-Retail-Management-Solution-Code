using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Organization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

/// <summary>
/// W1 NR-01: organisation scope (legal entities, shops, godowns, counters).
/// Writes and grants: owner only. Structure: owner or manager, filtered to the caller's shops (W1 slice 2b).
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

    // W6 F-84: set or correct a legal entity's name and GSTIN (owner). Saved bills keep their details.
    [HttpPut("legal-entities/{legalEntityId:guid}")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> UpdateLegalEntity(Guid legalEntityId, [FromBody] UpdateLegalEntity_Command command)
    {
        command.LegalEntityId = legalEntityId;
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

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
    // ---------- W1 NR-02: per-shop access ----------

    /// <summary>The current user's resolved shop scope (for the shop switcher). Any signed-in role.</summary>
    [HttpGet("my-scope")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetMyScope()
    {
        var result = await _mediator.Send(new GetMyShopScope_Query());
        return Ok(result.Data);
    }

        /// <summary>Active managers and cashiers, for the staff access screen.</summary>
    [HttpGet("staff")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> ListStaff()
    {
        var result = await _mediator.Send(new ListStaff_Query());
        return Ok(result.Data);
    }

    // W6-C06: staff logins (managers and cashiers, also switched-off ones), switch off / on and role change (owner).
    [HttpGet("staff/accounts")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> ListStaffAccounts()
    {
        var result = await _mediator.Send(new ListStaffAccounts_Query());
        return Ok(result.Data);
    }

    [HttpPost("staff/{userId:guid}/active")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> SetStaffActive(Guid userId, [FromBody] SetStaffActive_Command command)
    {
        command.UserId = userId;
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(result.Data) : StaffFailure(result.Code, result.Error);
    }

    [HttpPost("staff/{userId:guid}/role")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> SetStaffRole(Guid userId, [FromBody] SetStaffRole_Command command)
    {
        command.UserId = userId;
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(result.Data) : StaffFailure(result.Code, result.Error);
    }

    private IActionResult StaffFailure(string? code, string? error) => code switch
    {
        StaffErrors.NotFound => NotFound(new { error, code }),
        StaffErrors.Self or StaffErrors.NotStaff => StatusCode(StatusCodes.Status403Forbidden, new { error, code }),
        _ => BadRequest(new { error, code }),
    };

    [HttpGet("grants")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> ListGrants([FromQuery] Guid? userId, [FromQuery] Guid? shopId, [FromQuery] bool includeInactive = false)
    {
        var result = await _mediator.Send(new ListShopGrants_Query { UserId = userId, ShopId = shopId, IncludeInactive = includeInactive });
        return Ok(result.Data);
    }

    [HttpPost("grants")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Grant([FromBody] GrantShopAccess_Command command)
    {
        var result = await _mediator.Send(command);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPost("grants/{grantId:guid}/revoke")]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Revoke(Guid grantId)
    {
        var result = await _mediator.Send(new RevokeShopAccess_Command { GrantId = grantId });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    private IActionResult Failure(string? code, string? error) => code switch
    {
        "NOT_FOUND" => NotFound(new { error }),
        "DUPLICATE" or "ALREADY_REVOKED" => Conflict(new { error }),
        _ => BadRequest(new { error }),
    };
    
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