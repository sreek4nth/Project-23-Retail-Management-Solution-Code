using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Catalog.Barcodes;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

/// <summary>
/// W7-4 (GAP-W7-003): barcodes of an existing item (variant). Everyone can read; Owner and Manager add, correct
/// or remove (the same roles as variants and units). The server checks every rule; the screen only helps.
/// </summary>
[ApiController]
[Route("api/products/{productId:guid}/variants/{variantId:guid}/barcodes")]
[Authorize]
public class VariantBarcodesController : ControllerBase
{
    private readonly IMediator _mediator;

    public VariantBarcodesController(IMediator mediator) => _mediator = mediator;

    public class Barcode_Request
    {
        public string? Barcode { get; set; }
        public Guid? UnitId { get; set; }
        public string? Note { get; set; }
    }

    [HttpGet]
    [Authorize(Policy = PolicyNames.RequireCashier)]
    public async Task<IActionResult> Get(Guid productId, Guid variantId)
    {
        var result = await _mediator.Send(new VariantBarcodes_Get_Query { ProductId = productId, VariantId = variantId });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPost]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Add(Guid productId, Guid variantId, [FromBody] Barcode_Request body)
    {
        var result = await _mediator.Send(new VariantBarcodes_Add_Command
        {
            ProductId = productId, VariantId = variantId, Barcode = body.Barcode, UnitId = body.UnitId, Note = body.Note,
        });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Update(Guid productId, Guid variantId, Guid id, [FromBody] Barcode_Request body)
    {
        var result = await _mediator.Send(new VariantBarcodes_Update_Command
        {
            ProductId = productId, VariantId = variantId, Id = id, Barcode = body.Barcode, UnitId = body.UnitId, Note = body.Note,
        });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PolicyNames.RequireManager)]
    public async Task<IActionResult> Remove(Guid productId, Guid variantId, Guid id)
    {
        var result = await _mediator.Send(new VariantBarcodes_Remove_Command { ProductId = productId, VariantId = variantId, Id = id });
        return result.IsSuccess ? Ok(result.Data) : Failure(result.Code, result.Error);
    }

    private IActionResult Failure(string? code, string? error) => code switch
    {
        BarcodeErrors.NotFound => NotFound(new { error }),
        BarcodeErrors.Duplicate or BarcodeErrors.SkuConflict => Conflict(new { error, code }),
        _ => BadRequest(new { error, code }),
    };
}
