using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Catalog.Barcodes;

// W7-4 (GAP-W7-003, authorized in the review of the W7 corrections): barcodes of an EXISTING item (variant).
// Before W7-4 a barcode could only be written by the catalog import when it created a new item.
// - Owner and Manager add, correct or remove a barcode (the controller enforces the roles); everyone can read.
// - A barcode is unique in the business, ignoring case and surrounding spaces, and is never the SKU of an item,
//   because the scanner matches a barcode OR a SKU exactly: one scan must always find one item.
// - A barcode can name one of the item's units (the BOX barcode of a pack of 12 PCS), so the scan adds 1 BOX.
//   No unit (or the base unit) = 1 base unit, as for every barcode before W7-4.
// - Only the barcode row changes: the item, its SKU, stock and every saved bill stay as they are (bills keep their
//   own item snapshot; a barcode is not stored on any bill). Each change is in the audit log of the item.
// - The existing table, unique index and scanner lookup are reused (one nullable column added for the unit).

public class VariantBarcodeDto
{
    public Guid Id { get; set; }
    public string Barcode { get; set; } = string.Empty;
    public Guid? UnitId { get; set; }
    public string? UnitCode { get; set; }
    /// <summary>Base units added by one scan (1 when no unit).</summary>
    public decimal Factor { get; set; } = 1m;
    public string? Note { get; set; }
}

public static class BarcodeErrors
{
    public const string NotFound = "NOT_FOUND";
    public const string Invalid = "INVALID_BARCODE";
    public const string Duplicate = "DUPLICATE_BARCODE";
    public const string SkuConflict = "BARCODE_IS_A_SKU";
    public const string UnitNotSet = "UNIT_NOT_SET";
    public const string TooMany = "TOO_MANY_BARCODES";
}

public static class VariantBarcodeRules
{
    public const int MaxLength = 100;   // the column size
    public const int MaxNote = 200;
    public const int MaxPerItem = 20;

    /// <summary>Trimmed barcode, or an error: printable characters only (no spaces inside), 1 to 100 long.</summary>
    public static (string? Value, string? Error) Clean(string? raw)
    {
        var value = (raw ?? string.Empty).Trim();
        if (value.Length == 0) return (null, "Enter the barcode.");
        if (value.Length > MaxLength) return (null, $"A barcode is at most {MaxLength} characters.");
        if (value.Any(c => c < '!' || c > '~'))
            return (null, "A barcode has letters, digits and symbols only (no spaces or special characters).");
        return (value, null);
    }

    public static string? CleanNote(string? note)
    {
        var n = note?.Trim();
        return string.IsNullOrEmpty(n) ? null : n;
    }

    public static Task<ProductVariant?> VariantAsync(IAppDbContext db, Guid tenantId, Guid productId, Guid variantId, CancellationToken ct) =>
        db.ProductVariants.FirstOrDefaultAsync(v => v.Id == variantId && v.ProductId == productId && v.TenantId == tenantId, ct);

    /// <summary>Rules shared by add and correct. exceptId = the barcode row being corrected.</summary>
    public static async Task<(Guid? UnitId, string? UnitCode, string? Error, string? Code)> CheckAsync(
        IAppDbContext db, Guid tenantId, Guid variantId, string barcode, Guid? unitId, Guid? exceptId, CancellationToken ct)
    {
        var lower = barcode.ToLower();
        var other = await db.ProductVariantBarcodes.AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.Barcode.ToLower() == lower && b.Id != exceptId)
            .Select(b => new { b.ProductVariantId, b.ProductVariant.Sku })
            .FirstOrDefaultAsync(ct);
        if (other is not null)
            return (null, null, other.ProductVariantId == variantId
                ? $"{barcode} is already a barcode of this item."
                : $"{barcode} is already the barcode of {other.Sku}. One barcode can belong to one item only.", BarcodeErrors.Duplicate);

        var sku = await db.ProductVariants.AsNoTracking()
            .Where(v => v.TenantId == tenantId && v.Sku.ToLower() == lower)
            .Select(v => new { v.Id, v.Sku })
            .FirstOrDefaultAsync(ct);
        if (sku is not null)
            return (null, null, sku.Id == variantId
                ? $"{barcode} is this item's SKU; the scanner already finds the item by it."
                : $"{barcode} is the SKU of {sku.Sku}. A scan must find one item only.", BarcodeErrors.SkuConflict);

        if (unitId is null) return (null, null, null, null);
        var unit = await db.ProductVariantUnits.AsNoTracking()
            .Where(u => u.ProductVariantId == variantId && u.TenantId == tenantId && u.UnitOfMeasureId == unitId)
            .Select(u => new { u.IsBase, u.UnitOfMeasure.Code, u.UnitOfMeasure.IsActive })
            .FirstOrDefaultAsync(ct);
        if (unit is null) return (null, null, "This unit is not set for the item. Add it under Units first.", BarcodeErrors.UnitNotSet);
        if (!unit.IsActive) return (null, null, $"Unit {unit.Code} is inactive.", BarcodeErrors.UnitNotSet);
        // The base unit is the same as no unit: stored as none, so it means what every older barcode means.
        if (unit.IsBase) return (null, null, null, null);
        return (unitId, unit.Code, null, null);
    }

    public static async Task<List<VariantBarcodeDto>> ListAsync(IAppDbContext db, Guid tenantId, Guid variantId, CancellationToken ct)
    {
        var rows = await db.ProductVariantBarcodes.AsNoTracking()
            .Where(b => b.ProductVariantId == variantId && b.TenantId == tenantId)
            .OrderBy(b => b.CreatedAt).ThenBy(b => b.Barcode)
            .Select(b => new { b.Id, b.Barcode, b.UnitOfMeasureId, Code = b.UnitOfMeasure != null ? b.UnitOfMeasure.Code : null, b.Note })
            .ToListAsync(ct);
        var factors = await db.ProductVariantUnits.AsNoTracking()
            .Where(u => u.ProductVariantId == variantId && u.TenantId == tenantId)
            .ToDictionaryAsync(u => u.UnitOfMeasureId, u => u.Factor, ct);
        return rows.Select(r => new VariantBarcodeDto
        {
            Id = r.Id, Barcode = r.Barcode, UnitId = r.UnitOfMeasureId, UnitCode = r.Code, Note = r.Note,
            Factor = r.UnitOfMeasureId is { } u && factors.TryGetValue(u, out var f) ? f : 1m,
        }).ToList();
    }

    public static string Describe(string barcode, string? unitCode) => unitCode is null ? barcode : $"{barcode} (1 {unitCode})";
}

// -- List ------------------------------------------------------------------------------
public class VariantBarcodes_Get_Query : IRequest<Result<List<VariantBarcodeDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
}

public class VariantBarcodes_Get_Handler : IRequestHandler<VariantBarcodes_Get_Query, Result<List<VariantBarcodeDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public VariantBarcodes_Get_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<List<VariantBarcodeDto>>> Handle(VariantBarcodes_Get_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (await VariantBarcodeRules.VariantAsync(_db, tenantId, request.ProductId, request.VariantId, ct) is null)
            return Result<List<VariantBarcodeDto>>.Failure("Item not found.", BarcodeErrors.NotFound);
        return Result<List<VariantBarcodeDto>>.Success(await VariantBarcodeRules.ListAsync(_db, tenantId, request.VariantId, ct));
    }
}

// -- Add ---------------------------------------------------------------------------------
public class VariantBarcodes_Add_Command : IRequest<Result<List<VariantBarcodeDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public string? Barcode { get; set; }
    public Guid? UnitId { get; set; }
    public string? Note { get; set; }
}

public class VariantBarcodes_Add_Handler : IRequestHandler<VariantBarcodes_Add_Command, Result<List<VariantBarcodeDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogService _audit;

    public VariantBarcodes_Add_Handler(IAppDbContext db, ITenantContext tenant, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _audit = audit;
    }

    public async Task<Result<List<VariantBarcodeDto>>> Handle(VariantBarcodes_Add_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var variant = await VariantBarcodeRules.VariantAsync(_db, tenantId, request.ProductId, request.VariantId, ct);
        if (variant is null)
            return Result<List<VariantBarcodeDto>>.Failure("Item not found.", BarcodeErrors.NotFound);

        var (barcode, error) = VariantBarcodeRules.Clean(request.Barcode);
        if (barcode is null)
            return Result<List<VariantBarcodeDto>>.Failure(error!, BarcodeErrors.Invalid);
        var note = VariantBarcodeRules.CleanNote(request.Note);
        if (note?.Length > VariantBarcodeRules.MaxNote)
            return Result<List<VariantBarcodeDto>>.Failure($"A note is at most {VariantBarcodeRules.MaxNote} characters.", BarcodeErrors.Invalid);

        if (await _db.ProductVariantBarcodes.CountAsync(b => b.ProductVariantId == variant.Id && b.TenantId == tenantId, ct) >= VariantBarcodeRules.MaxPerItem)
            return Result<List<VariantBarcodeDto>>.Failure($"An item can have at most {VariantBarcodeRules.MaxPerItem} barcodes.", BarcodeErrors.TooMany);

        var (unitId, unitCode, ruleError, code) = await VariantBarcodeRules.CheckAsync(_db, tenantId, variant.Id, barcode, request.UnitId, null, ct);
        if (ruleError is not null)
            return Result<List<VariantBarcodeDto>>.Failure(ruleError, code!);

        _db.ProductVariantBarcodes.Add(new ProductVariantBarcode
        {
            TenantId = tenantId, ProductVariantId = variant.Id, Barcode = barcode, UnitOfMeasureId = unitId, Note = note,
        });
        _audit.LogInTransaction(AuditAction.ProductBarcodeChanged, nameof(ProductVariant),
            $"Barcode {VariantBarcodeRules.Describe(barcode, unitCode)} added to {variant.Sku}.", variant.Id);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The unique index caught a barcode saved by someone else at the same moment.
            return Result<List<VariantBarcodeDto>>.Failure($"{barcode} was just saved by someone else. Reload.", BarcodeErrors.Duplicate);
        }
        return Result<List<VariantBarcodeDto>>.Success(await VariantBarcodeRules.ListAsync(_db, tenantId, variant.Id, ct));
    }
}

// -- Correct (value, unit or note) ----------------------------------------------------------
public class VariantBarcodes_Update_Command : IRequest<Result<List<VariantBarcodeDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public Guid Id { get; set; }
    public string? Barcode { get; set; }
    public Guid? UnitId { get; set; }
    public string? Note { get; set; }
}

public class VariantBarcodes_Update_Handler : IRequestHandler<VariantBarcodes_Update_Command, Result<List<VariantBarcodeDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogService _audit;

    public VariantBarcodes_Update_Handler(IAppDbContext db, ITenantContext tenant, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _audit = audit;
    }

    public async Task<Result<List<VariantBarcodeDto>>> Handle(VariantBarcodes_Update_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var variant = await VariantBarcodeRules.VariantAsync(_db, tenantId, request.ProductId, request.VariantId, ct);
        if (variant is null)
            return Result<List<VariantBarcodeDto>>.Failure("Item not found.", BarcodeErrors.NotFound);
        var row = await _db.ProductVariantBarcodes.Include(b => b.UnitOfMeasure)
            .FirstOrDefaultAsync(b => b.Id == request.Id && b.ProductVariantId == variant.Id && b.TenantId == tenantId, ct);
        if (row is null)
            return Result<List<VariantBarcodeDto>>.Failure("Barcode not found on this item.", BarcodeErrors.NotFound);

        var (barcode, error) = VariantBarcodeRules.Clean(request.Barcode);
        if (barcode is null)
            return Result<List<VariantBarcodeDto>>.Failure(error!, BarcodeErrors.Invalid);
        var note = VariantBarcodeRules.CleanNote(request.Note);
        if (note?.Length > VariantBarcodeRules.MaxNote)
            return Result<List<VariantBarcodeDto>>.Failure($"A note is at most {VariantBarcodeRules.MaxNote} characters.", BarcodeErrors.Invalid);

        var (unitId, unitCode, ruleError, code) = await VariantBarcodeRules.CheckAsync(_db, tenantId, variant.Id, barcode, request.UnitId, row.Id, ct);
        if (ruleError is not null)
            return Result<List<VariantBarcodeDto>>.Failure(ruleError, code!);

        var before = VariantBarcodeRules.Describe(row.Barcode, row.UnitOfMeasure?.Code);
        var after = VariantBarcodeRules.Describe(barcode, unitCode);
        if (before != after || row.Note != note)
        {
            row.Barcode = barcode;
            row.UnitOfMeasureId = unitId;
            row.Note = note;
            _audit.LogInTransaction(AuditAction.ProductBarcodeChanged, nameof(ProductVariant),
                before == after ? $"Barcode {after} of {variant.Sku}: note changed." : $"Barcode of {variant.Sku} corrected from {before} to {after}.",
                variant.Id);
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                return Result<List<VariantBarcodeDto>>.Failure($"{barcode} was just saved by someone else. Reload.", BarcodeErrors.Duplicate);
            }
        }
        return Result<List<VariantBarcodeDto>>.Success(await VariantBarcodeRules.ListAsync(_db, tenantId, variant.Id, ct));
    }
}

// -- Remove ----------------------------------------------------------------------------------
public class VariantBarcodes_Remove_Command : IRequest<Result<List<VariantBarcodeDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public Guid Id { get; set; }
}

public class VariantBarcodes_Remove_Handler : IRequestHandler<VariantBarcodes_Remove_Command, Result<List<VariantBarcodeDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogService _audit;

    public VariantBarcodes_Remove_Handler(IAppDbContext db, ITenantContext tenant, IAuditLogService audit)
    {
        _db = db;
        _tenant = tenant;
        _audit = audit;
    }

    public async Task<Result<List<VariantBarcodeDto>>> Handle(VariantBarcodes_Remove_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        var variant = await VariantBarcodeRules.VariantAsync(_db, tenantId, request.ProductId, request.VariantId, ct);
        if (variant is null)
            return Result<List<VariantBarcodeDto>>.Failure("Item not found.", BarcodeErrors.NotFound);
        var row = await _db.ProductVariantBarcodes.Include(b => b.UnitOfMeasure)
            .FirstOrDefaultAsync(b => b.Id == request.Id && b.ProductVariantId == variant.Id && b.TenantId == tenantId, ct);
        if (row is null)
            return Result<List<VariantBarcodeDto>>.Failure("Barcode not found on this item.", BarcodeErrors.NotFound);

        _db.ProductVariantBarcodes.Remove(row);
        _audit.LogInTransaction(AuditAction.ProductBarcodeChanged, nameof(ProductVariant),
            $"Barcode {VariantBarcodeRules.Describe(row.Barcode, row.UnitOfMeasure?.Code)} removed from {variant.Sku}.", variant.Id);
        await _db.SaveChangesAsync(ct);
        return Result<List<VariantBarcodeDto>>.Success(await VariantBarcodeRules.ListAsync(_db, tenantId, variant.Id, ct));
    }
}
