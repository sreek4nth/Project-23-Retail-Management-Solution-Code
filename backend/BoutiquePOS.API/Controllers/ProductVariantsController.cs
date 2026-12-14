using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.ProductVariants.Create;
using BoutiquePOS.Application.Features.ProductVariants.Deactivate;
using BoutiquePOS.Application.Features.ProductVariants.GetAll;
using BoutiquePOS.Application.Features.ProductVariants.GetById;
using BoutiquePOS.Application.Features.ProductVariants.Update;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/products/{productId:guid}/variants")]
[Authorize]
public class ProductVariantsController : ControllerBase
{
    private readonly IMediator _mediator;

    public ProductVariantsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetAll(Guid productId, [FromQuery] bool? isActive = true)
    {
        var result = await _mediator.Send(new ProductVariant_GetAll_Query
        {
            ProductId = productId,
            IsActive = isActive
        });
        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpGet("{variantId:guid}")]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> GetById(Guid productId, Guid variantId)
    {
        var result = await _mediator.Send(new ProductVariant_GetById_Query
        {
            ProductId = productId,
            VariantId = variantId
        });
        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Create(Guid productId, [FromBody] ProductVariant_Create_Command command)
    {
        command.ProductId = productId;
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return CreatedAtAction(
            nameof(GetById),
            new { productId, variantId = result.Data!.Id },
            result.Data);
    }

    [HttpPut("{variantId:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Update(Guid productId, Guid variantId, [FromBody] ProductVariant_Update_Command command)
    {
        command.ProductId = productId;
        command.VariantId = variantId;
        var result = await _mediator.Send(command);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpDelete("{variantId:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Deactivate(Guid productId, Guid variantId)
    {
        var result = await _mediator.Send(new ProductVariant_Deactivate_Command
        {
            ProductId = productId,
            VariantId = variantId
        });
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(new { message = "Variant deactivated successfully." });
    }
}
