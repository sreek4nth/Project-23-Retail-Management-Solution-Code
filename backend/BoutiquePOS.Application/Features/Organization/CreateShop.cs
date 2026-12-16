using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

// W1 NR-01: create a shop under an active legal entity of the current group. No fixed shop count.

public class CreateShop_Command : IRequest<Result<OrganizationItem_Response>>
{
    public Guid LegalEntityId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public class CreateShop_Validator : AbstractValidator<CreateShop_Command>
{
    public CreateShop_Validator()
    {
        RuleFor(x => x.LegalEntityId).NotEmpty();
        RuleFor(x => x.Code)
            .Must(c => OrganizationRules.CodePattern().IsMatch(OrganizationRules.NormalizeCode(c)))
            .WithMessage("Code must be 1-20 characters: letters, digits or '-'.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(OrganizationRules.NameMaxLength);
    }
}

public class CreateShop_Handler : IRequestHandler<CreateShop_Command, Result<OrganizationItem_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public CreateShop_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<OrganizationItem_Response>> Handle(CreateShop_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        // The tenant filter already hides other groups; the explicit TenantId check keeps it fail-closed.
        var parentOk = await _context.LegalEntities
            .AnyAsync(e => e.Id == request.LegalEntityId && e.TenantId == tenantId && e.IsActive, cancellationToken);
        if (!parentOk)
            return Result<OrganizationItem_Response>.Failure("Legal entity not found or inactive.", "NOT_FOUND");

        var code = OrganizationRules.NormalizeCode(request.Code);
        var duplicate = await _context.Shops
            .AnyAsync(s => s.TenantId == tenantId && s.Code == code, cancellationToken);
        if (duplicate)
            return Result<OrganizationItem_Response>.Failure($"A shop with code '{code}' already exists.", "DUPLICATE");

        var shop = new Shop
        {
            TenantId = tenantId,
            LegalEntityId = request.LegalEntityId,
            Code = code,
            Name = request.Name.Trim(),
        };
        _context.Shops.Add(shop);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<OrganizationItem_Response>.Success(new OrganizationItem_Response
        {
            Id = shop.Id, ParentId = shop.LegalEntityId, Code = shop.Code, Name = shop.Name, IsActive = shop.IsActive,
        });
    }
}