using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Brands.Update;

public class Brand_Update_Command : IRequest<Result<Brand_Update_Response>>
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public class Brand_Update_Response
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class Brand_Update_Validator : AbstractValidator<Brand_Update_Command>
{
    public Brand_Update_Validator()
    {
        RuleFor(x => x.Id).NotEmpty().WithMessage("Brand ID is required.");
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Brand name is required.")
            .MaximumLength(150).WithMessage("Brand name must not exceed 150 characters.");
        RuleFor(x => x.Description)
            .MaximumLength(500).WithMessage("Description must not exceed 500 characters.")
            .When(x => x.Description != null);
    }
}

public class Brand_Update_Handler : IRequestHandler<Brand_Update_Command, Result<Brand_Update_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Brand_Update_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Brand_Update_Response>> Handle(
        Brand_Update_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var brand = await _context.Brands
            .FirstOrDefaultAsync(b => b.Id == request.Id && b.TenantId == tenantId, cancellationToken);

        if (brand is null)
            return Result<Brand_Update_Response>.Failure("Brand not found.");

        var nameConflict = await _context.Brands
            .AnyAsync(b => b.TenantId == tenantId &&
                           b.Name == request.Name &&
                           b.Id != request.Id &&
                           b.IsActive,
                      cancellationToken);

        if (nameConflict)
            return Result<Brand_Update_Response>.Failure($"A brand named '{request.Name}' already exists.");

        brand.Name = request.Name.Trim();
        brand.Description = request.Description?.Trim();
        brand.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return Result<Brand_Update_Response>.Success(new Brand_Update_Response
        {
            Id = brand.Id,
            Name = brand.Name,
            Description = brand.Description,
            IsActive = brand.IsActive,
            UpdatedAt = brand.UpdatedAt
        });
    }
}
