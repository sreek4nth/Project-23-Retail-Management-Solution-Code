using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Categories.Create;
using BoutiquePOS.Application.Features.Categories.Deactivate;
using BoutiquePOS.Application.Features.Categories.GetAll;
using BoutiquePOS.Application.Features.Categories.GetById;
using BoutiquePOS.Application.Features.Categories.Update;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class CategoriesController : ControllerBase
{
    private readonly IMediator _mediator;

    public CategoriesController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetAll([FromQuery] bool? isActive = true)
    {
        var result = await _mediator.Send(new Category_GetAll_Query { IsActive = isActive });
        return Ok(result.Data);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var result = await _mediator.Send(new Category_GetById_Query { Id = id });
        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Create([FromBody] Category_Create_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return CreatedAtAction(nameof(GetById), new { id = result.Data!.Id }, result.Data);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Update(Guid id, [FromBody] Category_Update_Command command)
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
        var result = await _mediator.Send(new Category_Deactivate_Command { Id = id });
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(new { message = "Category deactivated successfully." });
    }
}
