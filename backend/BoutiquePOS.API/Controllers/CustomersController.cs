using BoutiquePOS.Application.Features.Customers.Create;
using BoutiquePOS.Application.Features.Customers.GetAll;
using BoutiquePOS.Application.Features.Customers.GetById;
using BoutiquePOS.Application.Features.Customers.GetPurchaseHistory;
using BoutiquePOS.Application.Features.Customers.GetSpendingSummary;
using BoutiquePOS.Application.Features.Customers.Update;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/customers")]
[Authorize]
public class CustomersController : ControllerBase
{
    private readonly IMediator _mediator;

    public CustomersController(IMediator mediator)
    {
        _mediator = mediator;
    }

    // GET /api/customers?searchTerm=abc&isActive=true
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? searchTerm,
        [FromQuery] bool? isActive = true,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new Customer_GetAll_Query { SearchTerm = searchTerm, IsActive = isActive }, ct);

        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error });
    }

    // GET /api/customers/{id}
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new Customer_GetById_Query { Id = id }, ct);

        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });

        return Ok(result.Data);
    }

    // POST /api/customers
    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] Customer_Create_Command command,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(command, ct);

        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });

        return CreatedAtAction(nameof(GetById),
            new { id = result.Data!.Id },
            result.Data);
    }

    // PUT /api/customers/{id}
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] Customer_Update_Command command,
        CancellationToken ct = default)
    {
        command.Id = id;
        var result = await _mediator.Send(command, ct);

        if (!result.IsSuccess)
            return result.Error!.Contains("not found")
                ? NotFound(new { error = result.Error })
                : BadRequest(new { error = result.Error });

        return Ok(result.Data);
    }

    // GET /api/customers/{id}/purchase-history
    [HttpGet("{id:guid}/purchase-history")]
    public async Task<IActionResult> GetPurchaseHistory(Guid id, CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new Customer_GetPurchaseHistory_Query { CustomerId = id }, ct);

        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });

        return Ok(result.Data);
    }

    // GET /api/customers/{id}/spending-summary
    [HttpGet("{id:guid}/spending-summary")]
    public async Task<IActionResult> GetSpendingSummary(Guid id, CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new Customer_GetSpendingSummary_Query { CustomerId = id }, ct);

        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });

        return Ok(result.Data);
    }
}