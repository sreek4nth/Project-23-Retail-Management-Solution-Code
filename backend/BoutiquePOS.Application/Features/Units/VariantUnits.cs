using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Units;

// W1 slice 6b (NR-05): units of one item (variant).
// - The base unit (stock is counted in it) can be set once. Changing it would change the meaning
//   of existing stock, so it is refused; a change needs a customer/data decision.
// - Extra units have an exact factor (1 BOX = 12 PCS) and can be added, changed or removed.
//   Later transactions (slice 6c) save the unit code and factor they used, so a change here
//   does not change old records.

public class VariantUnitDto
{
    public Guid Id { get; set; }
    public Guid UnitId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int DecimalPlaces { get; set; }
    public decimal Factor { get; set; }
    public bool IsBase { get; set; }
}

/// <summary>Finds the variant in this company and product. Shared by the handlers below.</summary>
internal static class VariantUnitLookup
{
    public static Task<bool> VariantExistsAsync(IAppDbContext db, Guid tenantId, Guid productId, Guid variantId, CancellationToken ct) =>
        db.ProductVariants.AnyAsync(v => v.Id == variantId && v.ProductId == productId && v.TenantId == tenantId, ct);

    public static Task<UnitOfMeasure?> ActiveUnitAsync(IAppDbContext db, Guid tenantId, Guid unitId, CancellationToken ct) =>
        db.UnitsOfMeasure.FirstOrDefaultAsync(u => u.Id == unitId && u.TenantId == tenantId && u.IsActive, ct);

    public static async Task<List<VariantUnitDto>> ListAsync(IAppDbContext db, Guid tenantId, Guid variantId, CancellationToken ct) =>
        await db.ProductVariantUnits.AsNoTracking()
            .Where(x => x.ProductVariantId == variantId && x.TenantId == tenantId)
            .OrderByDescending(x => x.IsBase).ThenBy(x => x.UnitOfMeasure.Code)
            .Select(x => new VariantUnitDto
            {
                Id = x.Id, UnitId = x.UnitOfMeasureId, Code = x.UnitOfMeasure.Code, Name = x.UnitOfMeasure.Name,
                DecimalPlaces = x.UnitOfMeasure.DecimalPlaces, Factor = x.Factor, IsBase = x.IsBase,
            })
            .ToListAsync(ct);
}

// -- List ---------------------------------------------------------------------
public class VariantUnits_Get_Query : IRequest<Result<List<VariantUnitDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
}

public class VariantUnits_Get_Handler : IRequestHandler<VariantUnits_Get_Query, Result<List<VariantUnitDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public VariantUnits_Get_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<List<VariantUnitDto>>> Handle(VariantUnits_Get_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await VariantUnitLookup.VariantExistsAsync(_db, tenantId, request.ProductId, request.VariantId, ct))
            return Result<List<VariantUnitDto>>.Failure("Variant not found.", "NOT_FOUND");
        return Result<List<VariantUnitDto>>.Success(await VariantUnitLookup.ListAsync(_db, tenantId, request.VariantId, ct));
    }
}

// -- Set the base unit (once) ---------------------------------------------------
public class VariantUnits_SetBase_Command : IRequest<Result<List<VariantUnitDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public Guid UnitId { get; set; }
}

public class VariantUnits_SetBase_Handler : IRequestHandler<VariantUnits_SetBase_Command, Result<List<VariantUnitDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public VariantUnits_SetBase_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<List<VariantUnitDto>>> Handle(VariantUnits_SetBase_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await VariantUnitLookup.VariantExistsAsync(_db, tenantId, request.ProductId, request.VariantId, ct))
            return Result<List<VariantUnitDto>>.Failure("Variant not found.", "NOT_FOUND");

        if (await _db.ProductVariantUnits.AnyAsync(x => x.ProductVariantId == request.VariantId && x.TenantId == tenantId && x.IsBase, ct))
            return Result<List<VariantUnitDto>>.Failure(
                "The base unit is already set. It cannot change, because existing stock is counted in it.", "BASE_ALREADY_SET");

        var unit = await VariantUnitLookup.ActiveUnitAsync(_db, tenantId, request.UnitId, ct);
        if (unit is null)
            return Result<List<VariantUnitDto>>.Failure("Unit not found or inactive.", "UNIT_NOT_FOUND");

        _db.ProductVariantUnits.Add(new ProductVariantUnit
        {
            TenantId = tenantId, ProductVariantId = request.VariantId, UnitOfMeasureId = unit.Id, Factor = 1m, IsBase = true,
        });
        await _db.SaveChangesAsync(ct);
        return Result<List<VariantUnitDto>>.Success(await VariantUnitLookup.ListAsync(_db, tenantId, request.VariantId, ct));
    }
}

// -- Add an extra unit ------------------------------------------------------------
public class VariantUnits_Add_Command : IRequest<Result<List<VariantUnitDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public Guid UnitId { get; set; }
    public decimal Factor { get; set; }
}

public class VariantUnits_Add_Handler : IRequestHandler<VariantUnits_Add_Command, Result<List<VariantUnitDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public VariantUnits_Add_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<List<VariantUnitDto>>> Handle(VariantUnits_Add_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await VariantUnitLookup.VariantExistsAsync(_db, tenantId, request.ProductId, request.VariantId, ct))
            return Result<List<VariantUnitDto>>.Failure("Variant not found.", "NOT_FOUND");

        var baseRow = await _db.ProductVariantUnits.Include(x => x.UnitOfMeasure)
            .FirstOrDefaultAsync(x => x.ProductVariantId == request.VariantId && x.TenantId == tenantId && x.IsBase, ct);
        if (baseRow is null)
            return Result<List<VariantUnitDto>>.Failure("Set the base unit first.", "BASE_NOT_SET");

        var unit = await VariantUnitLookup.ActiveUnitAsync(_db, tenantId, request.UnitId, ct);
        if (unit is null)
            return Result<List<VariantUnitDto>>.Failure("Unit not found or inactive.", "UNIT_NOT_FOUND");

        if (await _db.ProductVariantUnits.AnyAsync(x => x.ProductVariantId == request.VariantId && x.TenantId == tenantId && x.UnitOfMeasureId == unit.Id, ct))
            return Result<List<VariantUnitDto>>.Failure($"{unit.Code} is already a unit of this item.", "DUPLICATE_UNIT");

        var factorError = UnitConversion.CheckFactor(request.Factor, baseRow.UnitOfMeasure.Code, baseRow.UnitOfMeasure.DecimalPlaces);
        if (factorError is not null)
            return Result<List<VariantUnitDto>>.Failure(factorError, "INVALID_FACTOR");

        _db.ProductVariantUnits.Add(new ProductVariantUnit
        {
            TenantId = tenantId, ProductVariantId = request.VariantId, UnitOfMeasureId = unit.Id, Factor = request.Factor, IsBase = false,
        });
        await _db.SaveChangesAsync(ct);
        return Result<List<VariantUnitDto>>.Success(await VariantUnitLookup.ListAsync(_db, tenantId, request.VariantId, ct));
    }
}

// -- Change the factor of an extra unit ---------------------------------------------
public class VariantUnits_ChangeFactor_Command : IRequest<Result<List<VariantUnitDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public Guid Id { get; set; }
    public decimal Factor { get; set; }
}

public class VariantUnits_ChangeFactor_Handler : IRequestHandler<VariantUnits_ChangeFactor_Command, Result<List<VariantUnitDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public VariantUnits_ChangeFactor_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<List<VariantUnitDto>>> Handle(VariantUnits_ChangeFactor_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await VariantUnitLookup.VariantExistsAsync(_db, tenantId, request.ProductId, request.VariantId, ct))
            return Result<List<VariantUnitDto>>.Failure("Variant not found.", "NOT_FOUND");

        var row = await _db.ProductVariantUnits
            .FirstOrDefaultAsync(x => x.Id == request.Id && x.ProductVariantId == request.VariantId && x.TenantId == tenantId, ct);
        if (row is null)
            return Result<List<VariantUnitDto>>.Failure("Unit not found on this item.", "NOT_FOUND");
        if (row.IsBase)
            return Result<List<VariantUnitDto>>.Failure("The base unit factor is always 1.", "BASE_FACTOR");

        var baseUnit = await _db.ProductVariantUnits.Where(x => x.ProductVariantId == request.VariantId && x.TenantId == tenantId && x.IsBase)
            .Select(x => x.UnitOfMeasure).FirstAsync(ct);
        var factorError = UnitConversion.CheckFactor(request.Factor, baseUnit.Code, baseUnit.DecimalPlaces);
        if (factorError is not null)
            return Result<List<VariantUnitDto>>.Failure(factorError, "INVALID_FACTOR");

        row.Factor = request.Factor;
        row.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result<List<VariantUnitDto>>.Success(await VariantUnitLookup.ListAsync(_db, tenantId, request.VariantId, ct));
    }
}

// -- Remove an extra unit -------------------------------------------------------------
public class VariantUnits_Remove_Command : IRequest<Result<List<VariantUnitDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public Guid Id { get; set; }
}

public class VariantUnits_Remove_Handler : IRequestHandler<VariantUnits_Remove_Command, Result<List<VariantUnitDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public VariantUnits_Remove_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<List<VariantUnitDto>>> Handle(VariantUnits_Remove_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await VariantUnitLookup.VariantExistsAsync(_db, tenantId, request.ProductId, request.VariantId, ct))
            return Result<List<VariantUnitDto>>.Failure("Variant not found.", "NOT_FOUND");

        var row = await _db.ProductVariantUnits
            .FirstOrDefaultAsync(x => x.Id == request.Id && x.ProductVariantId == request.VariantId && x.TenantId == tenantId, ct);
        if (row is null)
            return Result<List<VariantUnitDto>>.Failure("Unit not found on this item.", "NOT_FOUND");
        if (row.IsBase)
            return Result<List<VariantUnitDto>>.Failure("The base unit cannot be removed.", "BASE_CANNOT_REMOVE");
        // W7-4 (GAP-W7-003): a barcode that sells in this unit would otherwise scan a unit the item no longer has.
        var barcode = await _db.ProductVariantBarcodes.AsNoTracking()
            .Where(b => b.ProductVariantId == request.VariantId && b.TenantId == tenantId && b.UnitOfMeasureId == row.UnitOfMeasureId)
            .Select(b => b.Barcode).FirstOrDefaultAsync(ct);
        if (barcode is not null)
            return Result<List<VariantUnitDto>>.Failure(
                $"Barcode {barcode} sells in this unit. Correct or remove the barcode first.", "UNIT_USED_BY_BARCODE");

        _db.ProductVariantUnits.Remove(row);
        await _db.SaveChangesAsync(ct);
        return Result<List<VariantUnitDto>>.Success(await VariantUnitLookup.ListAsync(_db, tenantId, request.VariantId, ct));
    }
}
