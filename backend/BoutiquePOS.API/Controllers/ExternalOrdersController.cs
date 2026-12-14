using BoutiquePOS.Application.Features.Integrations.OrderImport.GetAll;
using BoutiquePOS.Application.Features.Integrations.OrderImport.GetById;
using BoutiquePOS.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/external-orders")]
[Authorize(Policy = "RequireManager")]
public class ExternalOrdersController : ControllerBase
{
    private readonly IMediator _mediator;

    public ExternalOrdersController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] Guid? providerId, [FromQuery] ExternalOrderImportStatus? status, CancellationToken ct)
    {
        var result = await _mediator.Send(new OrderImport_GetAll_Query(providerId, status), ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new OrderImport_GetById_Query(id), ct);
        return Ok(result);
    }
}
