using BoutiquePOS.Application.Features.Integrations.ProductMapping.Create;
using BoutiquePOS.Application.Features.Integrations.ProductMapping.GetAll;
using BoutiquePOS.Application.Features.Integrations.ProductMapping.Update;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/integrations")]
[Authorize]
public class IntegrationMappingsController : ControllerBase
{
    private readonly IMediator _mediator;

    public IntegrationMappingsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("{providerId:guid}/mappings/products")]
    [Authorize(Policy = "RequireManager")]
    public async Task<IActionResult> GetAll(Guid providerId, CancellationToken ct)
    {
        var result = await _mediator.Send(new ProductMapping_GetAll_Query(providerId), ct);
        return Ok(result);
    }

    [HttpPost("{providerId:guid}/mappings/products")]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> Create(Guid providerId, [FromBody] CreateProductMappingRequest request, CancellationToken ct)
    {
        var command = new ProductMapping_Create_Command(
            providerId, request.ProductVariantId, request.ExternalProductId, request.ExternalVariantId, request.ExternalSku);
        var result = await _mediator.Send(command, ct);
        return Ok(result);
    }

    [HttpPut("mappings/products/{id:guid}")]
    [Authorize(Policy = "OwnerOrManager")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateProductMappingRequest request, CancellationToken ct)
    {
        var command = new ProductMapping_Update_Command(id, request.ExternalProductId, request.ExternalVariantId, request.ExternalSku);
        var result = await _mediator.Send(command, ct);
        return Ok(result);
    }
}

public record CreateProductMappingRequest(Guid ProductVariantId, string ExternalProductId, string ExternalVariantId, string ExternalSku);
public record UpdateProductMappingRequest(string ExternalProductId, string ExternalVariantId, string ExternalSku);
