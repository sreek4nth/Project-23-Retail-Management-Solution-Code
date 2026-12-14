using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Brands.Create;
using BoutiquePOS.Application.Features.Brands.Deactivate;
using BoutiquePOS.Application.Features.Brands.GetAll;
using BoutiquePOS.Application.Features.Brands.GetById;
using BoutiquePOS.Application.Features.Brands.Update;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class BrandsController : ControllerBase
{
    private readonly IMediator _mediator;

    public BrandsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetAll([FromQuery] bool? isActive = true)
    {
        var result = await _mediator.Send(new Brand_GetAll_Query { IsActive = isActive });
        return Ok(result.Data);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var result = await _mediator.Send(new Brand_GetById_Query { Id = id });
        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Create([FromBody] Brand_Create_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return CreatedAtAction(nameof(GetById), new { id = result.Data!.Id }, result.Data);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Update(Guid id, [FromBody] Brand_Update_Command command)
    {
        command.Id = id;
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Deactivate(Guid id)
    {
        var result = await _mediator.Send(new Brand_Deactivate_Command { Id = id });
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(new { message = "Brand deactivated successfully." });
    }
}
