using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Organization;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Organization;

// W1 NR-01: create a godown (stock location) or a counter (billing point) under an active shop.
// Codes are unique within the shop, so two shops may both have counter "C1".

public enum ShopLocationKind
{
    Godown = 1,
    Counter = 2,
}

public class CreateShopLocation_Command : IRequest<Result<OrganizationItem_Response>>
{
    public ShopLocationKind Kind { get; set; }
    public Guid ShopId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public class CreateShopLocation_Validator : AbstractValidator<CreateShopLocation_Command>
{
    public CreateShopLocation_Validator()
    {
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.ShopId).NotEmpty();
        RuleFor(x => x.Code)
            .Must(c => OrganizationRules.CodePattern().IsMatch(OrganizationRules.NormalizeCode(c)))
            .WithMessage("Code must be 1-20 characters: letters, digits or '-'.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(OrganizationRules.NameMaxLength);
    }
}

public class CreateShopLocation_Handler : IRequestHandler<CreateShopLocation_Command, Result<OrganizationItem_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public CreateShopLocation_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<OrganizationItem_Response>> Handle(CreateShopLocation_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var shopOk = await _context.Shops
            .AnyAsync(s => s.Id == request.ShopId && s.TenantId == tenantId && s.IsActive, cancellationToken);
        if (!shopOk)
            return Result<OrganizationItem_Response>.Failure("Shop not found or inactive.", "NOT_FOUND");

        var code = OrganizationRules.NormalizeCode(request.Code);
        var name = request.Name.Trim();
        Guid id;

        if (request.Kind == ShopLocationKind.Godown)
        {
            if (await _context.Godowns.AnyAsync(g => g.ShopId == request.ShopId && g.Code == code, cancellationToken))
                return Result<OrganizationItem_Response>.Failure($"This shop already has a godown with code '{code}'.", "DUPLICATE");
            var godown = new Godown { TenantId = tenantId, ShopId = request.ShopId, Code = code, Name = name };
            _context.Godowns.Add(godown);
            id = godown.Id;
        }
        else
        {
            if (await _context.Counters.AnyAsync(c => c.ShopId == request.ShopId && c.Code == code, cancellationToken))
                return Result<OrganizationItem_Response>.Failure($"This shop already has a counter with code '{code}'.", "DUPLICATE");
            var counter = new Counter { TenantId = tenantId, ShopId = request.ShopId, Code = code, Name = name };
            _context.Counters.Add(counter);
            id = counter.Id;
        }

        await _context.SaveChangesAsync(cancellationToken);

        return Result<OrganizationItem_Response>.Success(new OrganizationItem_Response
        {
            Id = id, ParentId = request.ShopId, Code = code, Name = name, IsActive = true,
        });
    }
}