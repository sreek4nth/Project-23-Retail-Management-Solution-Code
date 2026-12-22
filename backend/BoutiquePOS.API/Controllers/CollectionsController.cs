using BoutiquePOS.Application.Features.Collections.GetCollections;
using BoutiquePOS.Application.Features.Collections.IssueCollectionReversalToken;
using BoutiquePOS.Application.Features.Collections.ReverseCollection;
using BoutiquePOS.Application.Features.Collections.RecordCollection;
using BoutiquePOS.API.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/collections")]
[Authorize]
public class CollectionsController : ControllerBase
{
    private readonly IMediator _mediator;

    public CollectionsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    // POST /api/collections
    // Records a collection against a customer's receivable. FIFO allocation to
    // outstanding debit rows; residual becomes an unapplied credit row.
    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost]
    public async Task<IActionResult> Record(
        [FromBody] RecordCollection_Command command,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return StatusCode(201, result.Data);
    }

    // GET /api/collections/{customerId}
    // Collection history for a customer, newest first.
    [HttpGet("{customerId:guid}")]
    public async Task<IActionResult> GetForCustomer(Guid customerId, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetCollections_Query { CustomerId = customerId }, ct);
        if (!result.IsSuccess)
            return result.Error!.Contains("not found")
                ? NotFound(new { error = result.Error })
                : BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }
    // GET /api/collections/{customerId}/open-dues
    // W4 slice 2: the customer's open dues (oldest first) with their shop and entity, to choose what a receipt pays.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("{customerId:guid}/open-dues")]
    public async Task<IActionResult> GetOpenDues(Guid customerId, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new BoutiquePOS.Application.Features.Collections.GetOpenDues.GetOpenDues_Query { CustomerId = customerId }, ct);
        if (!result.IsSuccess)
            return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    // POST /api/collections/{id}/issue-reversal-token
    // Manager types email + PIN. Issues a 60-second Purpose=CollectionReversal token.
    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("{id:guid}/issue-reversal-token")]
    public async Task<IActionResult> IssueReversalToken(
        Guid id,
        [FromBody] IssueCollectionReversalToken_Command command,
        CancellationToken ct = default)
    {
        command.CustomerCollectionId = id;
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }

    // POST /api/collections/{id}/reverse
    // Consumes the token, marks collection + allocations reversed, writes compensating ledger row.
    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("{id:guid}/reverse")]
    public async Task<IActionResult> Reverse(
        Guid id,
        [FromBody] ReverseCollection_Command command,
        CancellationToken ct = default)
    {
        command.CustomerCollectionId = id;
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error, code = result.Code });
        return Ok(result.Data);
    }
}
