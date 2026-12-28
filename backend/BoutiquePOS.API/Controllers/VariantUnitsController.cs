using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Units;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

/// <summary>
/// W1 slice 6b (NR-05): units of one item (variant). Everyone can read; Owner and Manager change
/// (same roles as variants). The base unit is set once; extra units have an exact factor.
/// </summary>
[ApiController]
[Route("api/products/{productId:guid}/variants/{variantId:guid}/units")]
[Authorize]
public class VariantUnitsController : ControllerBase
{
    private readonly IMediator _mediator;

    public VariantUnitsController(IMediator mediator) => _mediator = mediator;

    public class BaseUnit_Request
    {
        public Guid UnitId { get; set; }
    }

    public class ExtraUnit_Request
    {
        public Guid UnitId { get; set; }
        public decimal Factor { get; set; }
    }

    public class Factor_Request
    {
        public decimal Factor { get; set; }
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Get(Guid productId, Guid variantId)
    {
        var result = await _mediator.Send(new VariantUnits_Get_Query { ProductId = productId, VariantId = variantId });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPut("base")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> SetBase(Guid productId, Guid variantId, [FromBody] BaseUnit_Request body)
    {
        var result = await _mediator.Send(new VariantUnits_SetBase_Command { ProductId = productId, VariantId = variantId, UnitId = body.UnitId });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Add(Guid productId, Guid variantId, [FromBody] ExtraUnit_Request body)
    {
        var result = await _mediator.Send(new VariantUnits_Add_Command
        {
            ProductId = productId, VariantId = variantId, UnitId = body.UnitId, Factor = body.Factor,
        });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> ChangeFactor(Guid productId, Guid variantId, Guid id, [FromBody] Factor_Request body)
    {
        var result = await _mediator.Send(new VariantUnits_ChangeFactor_Command
        {
            ProductId = productId, VariantId = variantId, Id = id, Factor = body.Factor,
        });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Remove(Guid productId, Guid variantId, Guid id)
    {
        var result = await _mediator.Send(new VariantUnits_Remove_Command { ProductId = productId, VariantId = variantId, Id = id });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    private IActionResult Failure(string? code, string? error) => code switch
    {
        "NOT_FOUND" => NotFound(new { error }),
        "BASE_ALREADY_SET" or "DUPLICATE_UNIT" or "UNIT_USED_BY_BARCODE" => Conflict(new { error }),
        _ => BadRequest(new { error }),
    };
}
