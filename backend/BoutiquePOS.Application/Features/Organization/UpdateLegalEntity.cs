using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

// W6 F-84: the owner sets or corrects a legal entity's name and GSTIN. New bills of that entity's shops use
// them (InvoiceIdentity); bills already made keep the name and GSTIN saved on them. The main entity's bills
// keep using the GST settings page. Audited with the old and new values.

public class UpdateLegalEntity_Command : IRequest<Result<OrganizationItem_Response>>
{
    public Guid LegalEntityId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Gstin { get; set; }
}

public class UpdateLegalEntity_Validator : AbstractValidator<UpdateLegalEntity_Command>
{
    public UpdateLegalEntity_Validator()
    {
        RuleFor(x => x.LegalEntityId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(OrganizationRules.NameMaxLength);
        RuleFor(x => x.Gstin)
            .Must(g => OrganizationRules.NormalizeGstin(g) is not { } v || OrganizationRules.GstinPattern().IsMatch(v))
            .WithMessage("GSTIN must be 15 characters: 2-digit state code followed by 13 letters or digits.");
    }
}

public class UpdateLegalEntity_Handler : IRequestHandler<UpdateLegalEntity_Command, Result<OrganizationItem_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogService _audit;

    public UpdateLegalEntity_Handler(IAppDbContext context, ITenantContext tenant, IAuditLogService audit)
    {
        _context = context;
        _tenant = tenant;
        _audit = audit;
    }

    public async Task<Result<OrganizationItem_Response>> Handle(UpdateLegalEntity_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var entity = await _context.LegalEntities
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.Id == request.LegalEntityId, cancellationToken);
        if (entity is null)
            return Result<OrganizationItem_Response>.Failure("Legal entity not found.", "NOT_FOUND");

        var name = request.Name.Trim();
        var gstin = OrganizationRules.NormalizeGstin(request.Gstin);
        if (await _context.LegalEntities.AnyAsync(e => e.TenantId == tenantId && e.Id != entity.Id && e.Name == name, cancellationToken))
            return Result<OrganizationItem_Response>.Failure($"A legal entity named '{name}' already exists.", "DUPLICATE");
        if (gstin is not null && await _context.LegalEntities.AnyAsync(e => e.TenantId == tenantId && e.Id != entity.Id && e.Gstin == gstin, cancellationToken))
            return Result<OrganizationItem_Response>.Failure($"GSTIN {gstin} is already used by another legal entity.", "DUPLICATE");

        if (entity.Name != name || entity.Gstin != gstin)
        {
            _audit.LogInTransaction(AuditAction.LegalEntityChanged, "LegalEntity",
                $"Legal entity changed: name '{entity.Name}' -> '{name}', GSTIN '{entity.Gstin ?? "none"}' -> '{gstin ?? "none"}'. Bills already made keep their saved details.",
                entity.Id);
            entity.Name = name;
            entity.Gstin = gstin;
            entity.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
        }

        return Result<OrganizationItem_Response>.Success(new OrganizationItem_Response
        {
            Id = entity.Id, ParentId = null, Code = null, Name = entity.Name, IsActive = entity.IsActive,
        });
    }
}
