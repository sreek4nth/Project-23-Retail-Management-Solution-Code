using BoutiquePOS.Application.Features.CustomerCredit.ApproveCreditLimitChange;
using BoutiquePOS.Application.Features.CustomerCredit.GetCreditLimit;
using BoutiquePOS.Application.Features.CustomerCredit.GetPendingCreditLimits;
using BoutiquePOS.Application.Features.CustomerCredit.IssueCreditLimitChangeToken;
using BoutiquePOS.Application.Features.CustomerCredit.RejectCreditLimitChange;
using BoutiquePOS.Application.Features.CustomerCredit.RequestCreditLimitChange;
using BoutiquePOS.Application.Features.CustomerCredit.SweepExpiredCreditLimitRequests;
using BoutiquePOS.API.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/credit-limits")]
[Authorize]
public class CreditLimitsController : ControllerBase
{
    private readonly IMediator _mediator;

    public CreditLimitsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    // POST /api/credit-limits
    // Creates a Pending credit-limit-change request. Manager/owner only.
    // Renamed from Request to RequestChange: CS0108 - Request collides with
    // ControllerBase.Request (the HttpRequest property). Route is unaffected,
    // it comes from [HttpPost] above, not the method name.
    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost]
    public async Task<IActionResult> RequestChange(
        [FromBody] RequestCreditLimitChange_Command command,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return StatusCode(201, result.Data);
    }

    // POST /api/credit-limits/{id}/issue-token
    // Manager types email + PIN, cashier hands terminal. Issues a 60-second
    // Purpose=CreditLimitChange token bound to the specific approved amount.
    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("{id:guid}/issue-token")]
    public async Task<IActionResult> IssueToken(
        Guid id,
        [FromBody] IssueCreditLimitChangeToken_Command command,
        CancellationToken ct = default)
    {
        command.CreditLimitApprovalId = id;
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // POST /api/credit-limits/{id}/approve
    // Consumes the token from issue-token, transitions Pending -> Approved.
    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("{id:guid}/approve")]
    public async Task<IActionResult> Approve(
        Guid id,
        [FromBody] ApproveCreditLimitChange_Command command,
        CancellationToken ct = default)
    {
        command.CreditLimitApprovalId = id;
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // POST /api/credit-limits/{id}/reject
    // Manager/owner rejects a Pending request with a reason. No token required.
    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(
        Guid id,
        [FromBody] RejectCreditLimitChange_Command command,
        CancellationToken ct = default)
    {
        command.CreditLimitApprovalId = id;
        var result = await _mediator.Send(command, ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // POST /api/credit-limits/sweep-expired
    // Admin-triggerable sweep. Phase E will schedule this; tests call it directly.
    [HttpPost("sweep-expired")]
    [Authorize(Policy = PolicyNames.OwnerOrManager)]   // W6-0a: an admin action, as its comment says (was any signed-in user)
    public async Task<IActionResult> SweepExpired(CancellationToken ct = default)
    {
        var result = await _mediator.Send(new SweepExpiredCreditLimitRequests_Command(), ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // GET /api/credit-limits/pending
    // Manager approval queue.
    // C4 final run, G-05 (maintainer decision 09 Dec 2026): Owner/Manager only, enforced at the API.
    [Authorize(Policy = PolicyNames.OwnerOrManager)]
    [HttpGet("pending")]
    public async Task<IActionResult> GetPending(CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetPendingCreditLimits_Query(), ct);
        if (!result.IsSuccess)
            return BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }

    // GET /api/credit-limits/{customerId}
    // Current approved limit + full request history for one customer.
    [HttpGet("{customerId:guid}")]
    public async Task<IActionResult> GetForCustomer(Guid customerId, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetCreditLimit_Query { CustomerId = customerId }, ct);
        if (!result.IsSuccess)
            return result.Error!.Contains("not found")
                ? NotFound(new { error = result.Error })
                : BadRequest(new { error = result.Error });
        return Ok(result.Data);
    }
}