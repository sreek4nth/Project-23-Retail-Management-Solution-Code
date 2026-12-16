using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Settings;
using BoutiquePOS.Domain.Entities.Settings;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

/// <summary>
/// W1 NR-22: versioned configuration. Everyone can read definitions and their effective values;
/// only the owner changes group/entity/shop/counter/user settings; any user may set their own preferences.
/// </summary>
[ApiController]
[Route("api/settings")]
[Authorize]
public class SettingsController : ControllerBase
{
    private readonly IMediator _mediator;

    public SettingsController(IMediator mediator) => _mediator = mediator;

    [HttpGet("definitions")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public IActionResult GetDefinitions([FromServices] ISettingRegistry registry) =>
        Ok(registry.All.OrderBy(d => d.Key).Select(d => new
        {
            d.Key, Type = d.Type.ToString(), DefaultValue = d.IsSecret ? "***" : d.DefaultValue,
            AllowedLevels = d.AllowedLevels.OrderBy(l => l).Select(l => l.ToString()),
            d.Description, d.Min, d.Max, d.MaxLength, d.Options, d.IsSecret,
        }));

    [HttpGet("effective")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetEffective([FromQuery] Guid? shopId, [FromQuery] Guid? counterId)
    {
        var result = await _mediator.Send(new GetEffectiveSettings_Query { ShopId = shopId, CounterId = counterId });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPut]
    [Authorize(Policy = PolicyNames.RequireOwner)]
    public async Task<IActionResult> Set([FromBody] SetSetting_Command command)
    {
        var result = await _mediator.Send(command);
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    public class MyPreference_Request
    {
        public string? Value { get; set; }
    }

    /// <summary>The current user's own preference (User level). Null value removes it.</summary>
    [HttpPut("me/{key}")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> SetMine(string key, [FromBody] MyPreference_Request body,
        [FromServices] ICurrentUserContext user)
    {
        var result = await _mediator.Send(new SetSetting_Command
        {
            Key = key, Level = ConfigLevel.User, ScopeId = user.UserId, Value = body.Value,
        });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    private IActionResult Failure(string? code, string? error) => code switch
    {
        "NOT_FOUND" or "UNKNOWN_KEY" => NotFound(new { error }),
        _ => BadRequest(new { error }),
    };
}