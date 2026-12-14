using BoutiquePOS.Application.Features.Tenants.SelfProvision;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class TenantsController : ControllerBase
{
    private readonly IMediator _mediator;

    public TenantsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Public self-signup: creates a new tenant (boutique) and its first
    /// BoutiqueOwner user, and returns a JWT so the owner lands directly in
    /// the app. Deliberately anonymous — there is no existing tenant/user to
    /// authenticate as at this point. Replaces the previous manual-SQL-insert
    /// workaround used since Phase 0.
    /// </summary>
    [HttpPost("signup")]
    [AllowAnonymous]
    public async Task<IActionResult> Signup([FromBody] Tenant_SelfProvision_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }
}