using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Products.Create;
using BoutiquePOS.Application.Features.Products.Deactivate;
using BoutiquePOS.Application.Features.Products.GetAll;
using BoutiquePOS.Application.Features.Products.GetById;
using BoutiquePOS.Application.Features.Products.GetPage;
using BoutiquePOS.Application.Features.Products.Update;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ProductsController : ControllerBase
{
    private readonly IMediator _mediator;

    public ProductsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetAll(
        [FromQuery] bool? isActive = true,
        [FromQuery] Guid? categoryId = null,
        [FromQuery] Guid? brandId = null)
    {
        var result = await _mediator.Send(new Product_GetAll_Query
        {
            IsActive = isActive,
            CategoryId = categoryId,
            BrandId = brandId
        });
        return Ok(result.Data);
    }

    /// <summary>Active products, one page at a time (W1 slice 5b-1).</summary>
    [HttpGet("page")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetPage([FromQuery] Product_GetPage_Query query)
    {
        var result = await _mediator.Send(query);
        return Ok(result.Data);
    }
    
    [HttpGet("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var result = await _mediator.Send(new Product_GetById_Query { Id = id });
        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Create([FromBody] Product_Create_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return CreatedAtAction(nameof(GetById), new { id = result.Data!.Id }, result.Data);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Update(Guid id, [FromBody] Product_Update_Command command)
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
        var result = await _mediator.Send(new Product_Deactivate_Command { Id = id });
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(new { message = "Product deactivated successfully." });
    }
}
