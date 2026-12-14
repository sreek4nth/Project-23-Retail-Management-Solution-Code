using BoutiquePOS.Application.Common;
using BoutiquePOS.Application.Features.Billing.Drafts;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DraftsController : ControllerBase
{
    private readonly IMediator _mediator;

    public DraftsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpPost]
    public async Task<IActionResult> SaveDraft([FromBody] SaveDraft_Command command)
    {
        var result = await _mediator.Send(command);
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok(new { draftId = result.Data });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetDraft(Guid id)
    {
        var result = await _mediator.Send(new GetDraft_Query { DraftId = id });
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }

    [HttpGet]
    public async Task<IActionResult> GetMyDrafts(
        [FromServices] IAppDbContext db,
        [FromServices] ICurrentUserContext userContext,
        [FromServices] ITenantContext tenantContext)
    {
        var tenantId = tenantContext.TenantId;
        var userId = userContext.UserId;

        var drafts = await db.SaleDrafts
            .Where(d => d.TenantId == tenantId && d.CashierUserId == userId && d.SaleId == null)
            .OrderByDescending(d => d.LastModifiedAt)
            .Select(d => new { d.Id, d.ReferenceNote, d.LastModifiedAt, d.DraftPayloadJson, d.Revision, d.CustomerId })
            .ToListAsync();

        return Ok(drafts);
    }

    [HttpPost("{id}/mark-posted")]
    public async Task<IActionResult> MarkPosted(Guid id, [FromBody] MarkPostedRequest body)
    {
        var result = await _mediator.Send(new MarkDraftPosted_Command { DraftId = id, SaleId = body.SaleId });
        if (!result.IsSuccess) return BadRequest(new { error = result.Error });
        return Ok();
    }

    [HttpGet("{id}/validate")]
    public async Task<IActionResult> ValidateDraft(Guid id)
    {
        var result = await _mediator.Send(new ValidateDraft_Query { DraftId = id });
        if (!result.IsSuccess) return NotFound(new { error = result.Error });
        return Ok(result.Data);
    }
}

public record MarkPostedRequest(Guid SaleId);
