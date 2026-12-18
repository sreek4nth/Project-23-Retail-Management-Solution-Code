using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Rates;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

/// <summary>
/// W1 slice 7a (NR-06/NR-07): five selling rates of one item and their change history.
/// Everyone can read the rates (billing will need them); Owner and Manager change them and see the history.
/// </summary>
[ApiController]
[Route("api/products/{productId:guid}/variants/{variantId:guid}/rates")]
[Authorize]
public class VariantRatesController : ControllerBase
{
    private readonly IMediator _mediator;

    public VariantRatesController(IMediator mediator) => _mediator = mediator;

    public class Rates_Request
    {
        public List<VariantRateDto> Rates { get; set; } = new();
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Get(Guid productId, Guid variantId)
    {
        var result = await _mediator.Send(new VariantRates_Get_Query { ProductId = productId, VariantId = variantId });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPut]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Set(Guid productId, Guid variantId, [FromBody] Rates_Request body)
    {
        var result = await _mediator.Send(new VariantRates_Set_Command { ProductId = productId, VariantId = variantId, Rates = body.Rates });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpGet("history")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> History(Guid productId, Guid variantId, [FromQuery] int take = 50)
    {
        var result = await _mediator.Send(new VariantRates_History_Query { ProductId = productId, VariantId = variantId, Take = take });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    /// <summary>
    /// W1 slice 7b (NR-07): prices the item was sold and bought at (newest first). Shows cost, so Owner/Manager only.
    /// Route: /api/products/{productId}/variants/{variantId}/rates/price-history
    /// </summary>
    [HttpGet("price-history")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> PriceHistory(Guid productId, Guid variantId,
        [FromQuery] Guid? customerId, [FromQuery] Guid? supplierId, [FromQuery] int take = 50)
    {
        var result = await _mediator.Send(new PriceHistory_Query
        {
            ProductId = productId, VariantId = variantId, CustomerId = customerId, SupplierId = supplierId, Take = take,
        });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    private IActionResult Failure(string? code, string? error) => code switch
    {
        "NOT_FOUND" => NotFound(new { error }),
        _ => BadRequest(new { error }),
    };
}
