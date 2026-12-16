using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

// W1 NR-01: create a legal / GST entity in the current group (tenant).

public class CreateLegalEntity_Command : IRequest<Result<OrganizationItem_Response>>
{
    public string Name { get; set; } = string.Empty;
    public string? Gstin { get; set; }
}

public class CreateLegalEntity_Validator : AbstractValidator<CreateLegalEntity_Command>
{
    public CreateLegalEntity_Validator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(OrganizationRules.NameMaxLength);
        RuleFor(x => x.Gstin)
            .Must(g => OrganizationRules.NormalizeGstin(g) is not { } v || OrganizationRules.GstinPattern().IsMatch(v))
            .WithMessage("GSTIN must be 15 characters: 2-digit state code followed by 13 letters or digits.");
    }
}

public class CreateLegalEntity_Handler : IRequestHandler<CreateLegalEntity_Command, Result<OrganizationItem_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public CreateLegalEntity_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<OrganizationItem_Response>> Handle(CreateLegalEntity_Command request, CancellationToken cancellationToken)
    {
        var name = request.Name.Trim();
        var exists = await _context.LegalEntities
            .AnyAsync(e => e.TenantId == _tenant.TenantId && e.Name == name, cancellationToken);
        if (exists)
            return Result<OrganizationItem_Response>.Failure($"A legal entity named '{name}' already exists.", "DUPLICATE");

        var entity = new LegalEntity
        {
            TenantId = _tenant.TenantId,
            Name = name,
            Gstin = OrganizationRules.NormalizeGstin(request.Gstin),
        };
        _context.LegalEntities.Add(entity);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<OrganizationItem_Response>.Success(new OrganizationItem_Response
        {
            Id = entity.Id, ParentId = null, Code = null, Name = entity.Name, IsActive = entity.IsActive,
        });
    }
}

/// <summary>Response for any created organisation record.</summary>
public class OrganizationItem_Response
{
    public Guid Id { get; set; }
    public Guid? ParentId { get; set; }
    public string? Code { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}