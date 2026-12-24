using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Features.Suppliers.Create;
using BoutiquePOS.Application.Features.Suppliers.Update;
using BoutiquePOS.Application.Features.Suppliers.Deactivate;
using BoutiquePOS.Application.Features.Suppliers.GetAll;
using BoutiquePOS.Application.Features.Suppliers.GetById;
using BoutiquePOS.Application.Features.Suppliers.GetPurchaseHistory;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/suppliers")]
[Authorize]
public class SuppliersController : ControllerBase
{
    private readonly IMediator _mediator;

    public SuppliersController(IMediator mediator) => _mediator = mediator;

    // ── GET /api/suppliers ────────────────────────────────────────────────────
    // W6-0a (GAP-W6-001, cross-track F-79): supplier details (phone, GSTIN, terms) are for owner / manager, as the
    // supplier screens are; a cashier is refused on the server.
    [HttpGet]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? name,
        [FromQuery] string? phone,
        [FromQuery] string? gstin,
        [FromQuery] string? city,
        [FromQuery] string? contactPerson,
        [FromQuery] bool?   isActive,
        CancellationToken cancellationToken)
    {
        var query = new Supplier_GetAll_Query
        {
            Name          = name,
            Phone         = phone,
            Gstin         = gstin,
            City          = city,
            ContactPerson = contactPerson,
            IsActive      = isActive,
        };
        var result = await _mediator.Send(query, cancellationToken);
        return result.IsSuccess ? Ok(result.Data) : BadRequest(new { error = result.Error });
    }

    // ── GET /api/suppliers/{id} ───────────────────────────────────────────────
    [HttpGet("{id:guid}")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new Supplier_GetById_Query { SupplierId = id }, cancellationToken);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    // ── POST /api/suppliers ───────────────────────────────────────────────────
    [HttpPost]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> Create(
        [FromBody] Supplier_Create_Command command,
        CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return CreatedAtAction(nameof(GetById), new { id = result.Data!.SupplierId }, result.Data);
    }

    // ── PUT /api/suppliers/{id} ───────────────────────────────────────────────
    [HttpPut("{id:guid}")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] Supplier_Update_Command command,
        CancellationToken cancellationToken)
    {
        command.SupplierId = id;
        var result = await _mediator.Send(command, cancellationToken);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // ── PUT /api/suppliers/{id}/deactivate ────────────────────────────────────
    [HttpPut("{id:guid}/deactivate")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new Supplier_Deactivate_Command { SupplierId = id }, cancellationToken);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(new { message = "Supplier deactivated successfully." });
    }

    // ── GET /api/suppliers/{id}/purchase-history ──────────────────────────────
    [HttpGet("{id:guid}/purchase-history")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]   // W6-0a (GAP-W6-001)
    public async Task<IActionResult> GetPurchaseHistory(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(
            new Supplier_GetPurchaseHistory_Query { SupplierId = id }, cancellationToken);
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }
    // W3 slice 4 (NR-17): purchase terms of a supplier (frozen on each bill when it posts).
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("{id:guid}/terms")]
    public async Task<IActionResult> GetTerms(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new BoutiquePOS.Application.Features.SupplierBills.GetSupplierTerms_Query { SupplierId = id }, ct);
        return result.IsSuccess ? Ok(result.Data) : NotFound(new { error = result.Error, code = result.Code });
    }

    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPut("{id:guid}/terms")]
    public async Task<IActionResult> SetTerms(Guid id, [FromBody] BoutiquePOS.Application.Features.SupplierBills.SetSupplierTerms_Command command, CancellationToken ct)
    {
        command.SupplierId = id;
        var result = await _mediator.Send(command, ct);
        if (result.IsSuccess) return Ok(result.Data);
        var body = new { error = result.Error, code = result.Code };
        return result.Code == BoutiquePOS.Application.Features.SupplierBills.SupplierSettlementErrors.NotFound ? NotFound(body) : BadRequest(body);
    }
}