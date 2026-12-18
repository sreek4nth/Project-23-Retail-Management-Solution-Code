using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Units;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

/// <summary>
/// W1 slice 6a (NR-05): units list. Everyone can read it; Owner and Manager change it
/// (same roles as categories and brands). Units are deactivated, never deleted.
/// </summary>
[ApiController]
[Route("api/units")]
[Authorize]
public class UnitsController : ControllerBase
{
    private readonly IMediator _mediator;

    public UnitsController(IMediator mediator) => _mediator = mediator;

    public class Unit_Update_Request
    {
        public string Name { get; set; } = string.Empty;
        public int DecimalPlaces { get; set; }
    }

    public class Unit_SetActive_Request
    {
        public bool IsActive { get; set; }
    }

    /// <summary>isActive=true: active only; isActive=false: inactive only; no isActive: all units.</summary>
    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetAll([FromQuery] bool? isActive)
    {
        var result = await _mediator.Send(new Unit_GetAll_Query { IsActive = isActive });
        return Ok(result.Data);
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Create([FromBody] Unit_Create_Command command)
    {
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Update(Guid id, [FromBody] Unit_Update_Request body)
    {
        var result = await _mediator.Send(new Unit_Update_Command { Id = id, Name = body.Name, DecimalPlaces = body.DecimalPlaces });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPut("{id:guid}/active")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> SetActive(Guid id, [FromBody] Unit_SetActive_Request body)
    {
        var result = await _mediator.Send(new Unit_SetActive_Command { Id = id, IsActive = body.IsActive });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    private IActionResult Failure(string? code, string? error) => code switch
    {
        "NOT_FOUND" => NotFound(new { error }),
        "DUPLICATE_CODE" => Conflict(new { error }),
        _ => BadRequest(new { error }),
    };
}
