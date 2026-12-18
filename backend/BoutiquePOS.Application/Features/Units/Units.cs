using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Units;

// W1 slice 6a (NR-05): the list of units (PCS, BOX, KG ...).
// Real units and decimal places are customer decision DEC-06 / DEC-04; only test units until then.
// The code cannot change after creation, so later saved transactions keep a stable code.

public class UnitDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int DecimalPlaces { get; set; }
    public bool IsActive { get; set; }

    public static UnitDto From(UnitOfMeasure u) => new()
    {
        Id = u.Id, Code = u.Code, Name = u.Name, DecimalPlaces = u.DecimalPlaces, IsActive = u.IsActive,
    };
}

// -- List ---------------------------------------------------------------------
public class Unit_GetAll_Query : IRequest<Result<List<UnitDto>>>
{
    /// <summary>true = active only, false = inactive only, null = all.</summary>
    public bool? IsActive { get; set; } = true;
}

public class Unit_GetAll_Handler : IRequestHandler<Unit_GetAll_Query, Result<List<UnitDto>>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public Unit_GetAll_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<List<UnitDto>>> Handle(Unit_GetAll_Query request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var units = await _context.UnitsOfMeasure.AsNoTracking()
            .Where(u => u.TenantId == tenantId && (request.IsActive == null || u.IsActive == request.IsActive))
            .OrderBy(u => u.Code)
            .ToListAsync(cancellationToken);
        return Result<List<UnitDto>>.Success(units.Select(UnitDto.From).ToList());
    }
}

// -- Create -------------------------------------------------------------------
public class Unit_Create_Command : IRequest<Result<UnitDto>>
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int DecimalPlaces { get; set; }
}

public class Unit_Create_Validator : AbstractValidator<Unit_Create_Command>
{
    public Unit_Create_Validator()
    {
        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("Unit code is required.")
            .Matches("^[A-Za-z0-9]{1,10}$").WithMessage("Unit code must be 1 to 10 letters or numbers, with no spaces.");
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Unit name is required.")
            .MaximumLength(50).WithMessage("Unit name must not exceed 50 characters.");
        RuleFor(x => x.DecimalPlaces)
            .InclusiveBetween(0, 3).WithMessage("Decimal places must be between 0 and 3.");
    }
}

public class Unit_Create_Handler : IRequestHandler<Unit_Create_Command, Result<UnitDto>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public Unit_Create_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<UnitDto>> Handle(Unit_Create_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var code = request.Code.Trim().ToUpperInvariant();

        // Inactive units count too: a code is never reused for a different unit.
        if (await _context.UnitsOfMeasure.AnyAsync(u => u.TenantId == tenantId && u.Code == code, cancellationToken))
            return Result<UnitDto>.Failure($"A unit with code '{code}' already exists.", "DUPLICATE_CODE");

        var unit = new UnitOfMeasure
        {
            TenantId = tenantId,
            Code = code,
            Name = request.Name.Trim(),
            DecimalPlaces = request.DecimalPlaces,
            IsActive = true,
        };
        _context.UnitsOfMeasure.Add(unit);
        await _context.SaveChangesAsync(cancellationToken);
        return Result<UnitDto>.Success(UnitDto.From(unit));
    }
}

// -- Update (name and decimal places; the code stays) ----------------------------
public class Unit_Update_Command : IRequest<Result<UnitDto>>
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int DecimalPlaces { get; set; }
}

public class Unit_Update_Validator : AbstractValidator<Unit_Update_Command>
{
    public Unit_Update_Validator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Unit name is required.")
            .MaximumLength(50).WithMessage("Unit name must not exceed 50 characters.");
        RuleFor(x => x.DecimalPlaces)
            .InclusiveBetween(0, 3).WithMessage("Decimal places must be between 0 and 3.");
    }
}

public class Unit_Update_Handler : IRequestHandler<Unit_Update_Command, Result<UnitDto>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public Unit_Update_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<UnitDto>> Handle(Unit_Update_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var unit = await _context.UnitsOfMeasure
            .FirstOrDefaultAsync(u => u.Id == request.Id && u.TenantId == tenantId, cancellationToken);
        if (unit is null)
            return Result<UnitDto>.Failure("Unit not found.", "NOT_FOUND");

        unit.Name = request.Name.Trim();
        unit.DecimalPlaces = request.DecimalPlaces;
        unit.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return Result<UnitDto>.Success(UnitDto.From(unit));
    }
}

// -- Deactivate / activate again -------------------------------------------------
public class Unit_SetActive_Command : IRequest<Result<UnitDto>>
{
    public Guid Id { get; set; }
    public bool IsActive { get; set; }
}

public class Unit_SetActive_Handler : IRequestHandler<Unit_SetActive_Command, Result<UnitDto>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenant;

    public Unit_SetActive_Handler(IAppDbContext context, ITenantContext tenant)
    {
        _context = context;
        _tenant = tenant;
    }

    public async Task<Result<UnitDto>> Handle(Unit_SetActive_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;
        var unit = await _context.UnitsOfMeasure
            .FirstOrDefaultAsync(u => u.Id == request.Id && u.TenantId == tenantId, cancellationToken);
        if (unit is null)
            return Result<UnitDto>.Failure("Unit not found.", "NOT_FOUND");

        unit.IsActive = request.IsActive;
        unit.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return Result<UnitDto>.Success(UnitDto.From(unit));
    }
}
