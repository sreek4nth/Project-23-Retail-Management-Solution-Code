using BoutiquePOS.API.Authorization;
using BoutiquePOS.Application.Common.Documents;
using BoutiquePOS.Application.Features.SupplierDocuments;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BoutiquePOS.API.Controllers;

// W3 slice 6 (NR-13; DOC-12, DOC-13, DOC-16; check W3-03): supplier reading templates and item aliases.
// Owner/manager only. Saving a template makes a new version; old versions stay for the record.
[ApiController]
[Authorize(Policy = PolicyNames.OwnerOrManager)]
public class SupplierDocumentTemplatesController : ControllerBase
{
    private readonly IMediator _mediator;
    public SupplierDocumentTemplatesController(IMediator mediator) => _mediator = mediator;

    public sealed class SaveBody
    {
        public Guid? FamilyId { get; set; }
        public int? ExpectedVersion { get; set; }
        public Guid SupplierId { get; set; }
        public string Name { get; set; } = string.Empty;
        public SupplierTemplateRules Rules { get; set; } = new();
    }
    public sealed class ActiveBody { public bool IsActive { get; set; } }
    public sealed class TryBody
    {
        public Guid SupplierId { get; set; }
        public Guid DocumentId { get; set; }
        public SupplierTemplateRules Rules { get; set; } = new();
    }
    public sealed class AliasBody
    {
        public Guid SupplierId { get; set; }
        public string SupplierItemText { get; set; } = string.Empty;
        public Guid ProductVariantId { get; set; }
    }

    [HttpGet("api/supplier-document-templates")]
    public async Task<IActionResult> List([FromQuery] Guid? supplierId, [FromQuery] Guid? familyId, CancellationToken ct)
    {
        var r = await _mediator.Send(new ListTemplates_Query { SupplierId = supplierId, FamilyId = familyId }, ct);
        return Ok(r.Data);
    }

    [HttpPost("api/supplier-document-templates")]
    public async Task<IActionResult> Save([FromBody] SaveBody b, CancellationToken ct)
    {
        var r = await _mediator.Send(new SaveTemplate_Command { FamilyId = b.FamilyId, ExpectedVersion = b.ExpectedVersion, SupplierId = b.SupplierId, Name = b.Name, Rules = b.Rules }, ct);
        return r.IsSuccess ? Ok(r.Data) : Error(r.Error, r.Code);
    }

    [HttpPost("api/supplier-document-templates/{familyId:guid}/active")]
    public async Task<IActionResult> SetActive(Guid familyId, [FromBody] ActiveBody b, CancellationToken ct)
    {
        var r = await _mediator.Send(new SetTemplateActive_Command { FamilyId = familyId, IsActive = b.IsActive }, ct);
        return r.IsSuccess ? Ok(r.Data) : Error(r.Error, r.Code);
    }

    [HttpPost("api/supplier-document-templates/try")]
    public async Task<IActionResult> Try([FromBody] TryBody b, CancellationToken ct)
    {
        var r = await _mediator.Send(new TryTemplate_Query { SupplierId = b.SupplierId, DocumentId = b.DocumentId, Rules = b.Rules }, ct);
        return r.IsSuccess ? Ok(r.Data) : Error(r.Error, r.Code);
    }

    [HttpGet("api/supplier-item-aliases")]
    public async Task<IActionResult> Aliases([FromQuery] Guid supplierId, CancellationToken ct) =>
        Ok((await _mediator.Send(new ListItemAliases_Query { SupplierId = supplierId }, ct)).Data);

    [HttpPost("api/supplier-item-aliases")]
    public async Task<IActionResult> AddAlias([FromBody] AliasBody b, CancellationToken ct)
    {
        var r = await _mediator.Send(new AddItemAlias_Command { SupplierId = b.SupplierId, SupplierItemText = b.SupplierItemText, ProductVariantId = b.ProductVariantId }, ct);
        return r.IsSuccess ? Ok(r.Data) : Error(r.Error, r.Code);
    }

    [HttpDelete("api/supplier-item-aliases/{aliasId:guid}")]
    public async Task<IActionResult> RemoveAlias(Guid aliasId, CancellationToken ct)
    {
        var r = await _mediator.Send(new RemoveItemAlias_Command { AliasId = aliasId }, ct);
        return r.IsSuccess ? NoContent() : Error(r.Error, r.Code);
    }

    private IActionResult Error(string? error, string? code)
    {
        var body = new { error, code };
        return code switch
        {
            TemplateErrors.NotFound or TemplateErrors.AliasNotFound => NotFound(body),
            TemplateErrors.StaleVersion or TemplateErrors.AliasExists => Conflict(body),
            TemplateErrors.NothingToRead => UnprocessableEntity(body),
            _ => BadRequest(body),
        };
    }
}
