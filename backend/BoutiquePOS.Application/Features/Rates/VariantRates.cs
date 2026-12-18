using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Rates;

// W1 slice 7a (NR-06/NR-07): five selling rates per item and their change history.
// Slot names are settings (catalog.rate_name_1..5); real names and precedence are DEC-03.
// Billing does not use these rates yet (slice 7c); SellingPrice is unchanged.

public class VariantRateDto
{
    public int Slot { get; set; }
    public decimal? Price { get; set; } // null = no rate in this slot
}

public class VariantRateChangeDto
{
    public int Slot { get; set; }
    public decimal? OldPrice { get; set; }
    public decimal? NewPrice { get; set; }
    public Guid ChangedByUserId { get; set; }
    public string? ChangedByName { get; set; }
    public DateTime ChangedAt { get; set; }
}

public static class VariantRateRules
{
    public const int Slots = 5;
    public const decimal MaxPrice = 9_999_999_999_999_999.99m; // numeric(18,2)

    internal static Task<bool> VariantExistsAsync(IAppDbContext db, Guid tenantId, Guid productId, Guid variantId, CancellationToken ct) =>
        db.ProductVariants.AnyAsync(v => v.Id == variantId && v.ProductId == productId && v.TenantId == tenantId, ct);

    internal static async Task<List<VariantRateDto>> ReadAsync(IAppDbContext db, Guid tenantId, Guid variantId, CancellationToken ct)
    {
        var rows = await db.VariantRates.AsNoTracking()
            .Where(r => r.ProductVariantId == variantId && r.TenantId == tenantId)
            .ToListAsync(ct);
        return Enumerable.Range(1, Slots)
            .Select(slot => new VariantRateDto { Slot = slot, Price = rows.FirstOrDefault(r => r.Slot == slot)?.Price })
            .ToList();
    }
}

// -- Read the five rates --------------------------------------------------------
public class VariantRates_Get_Query : IRequest<Result<List<VariantRateDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
}

public class VariantRates_Get_Handler : IRequestHandler<VariantRates_Get_Query, Result<List<VariantRateDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public VariantRates_Get_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<List<VariantRateDto>>> Handle(VariantRates_Get_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await VariantRateRules.VariantExistsAsync(_db, tenantId, request.ProductId, request.VariantId, ct))
            return Result<List<VariantRateDto>>.Failure("Variant not found.", "NOT_FOUND");
        return Result<List<VariantRateDto>>.Success(await VariantRateRules.ReadAsync(_db, tenantId, request.VariantId, ct));
    }
}

// -- Save the five rates (one call for all slots) -----------------------------------
public class VariantRates_Set_Command : IRequest<Result<List<VariantRateDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public List<VariantRateDto> Rates { get; set; } = new();
}

public class VariantRates_Set_Validator : AbstractValidator<VariantRates_Set_Command>
{
    public VariantRates_Set_Validator()
    {
        RuleFor(x => x.Rates)
            .Must(r => r.Select(x => x.Slot).Distinct().Count() == r.Count)
            .WithMessage("Each rate slot can be given only once.");
        RuleForEach(x => x.Rates).ChildRules(rate =>
        {
            rate.RuleFor(r => r.Slot)
                .InclusiveBetween(1, VariantRateRules.Slots).WithMessage("Rate slot must be between 1 and 5.");
            rate.RuleFor(r => r.Price!.Value)
                .GreaterThanOrEqualTo(0).WithMessage("A rate cannot be negative.")
                .LessThanOrEqualTo(VariantRateRules.MaxPrice).WithMessage("The rate is too large.")
                .Must(p => decimal.Round(p, 2) == p).WithMessage("A rate can have at most 2 decimal places.")
                .When(r => r.Price.HasValue);
        });
    }
}

public class VariantRates_Set_Handler : IRequestHandler<VariantRates_Set_Command, Result<List<VariantRateDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICurrentUserContext _user;

    public VariantRates_Set_Handler(IAppDbContext db, ITenantContext tenant, ICurrentUserContext user)
    {
        _db = db;
        _tenant = tenant;
        _user = user;
    }

    public async Task<Result<List<VariantRateDto>>> Handle(VariantRates_Set_Command request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await VariantRateRules.VariantExistsAsync(_db, tenantId, request.ProductId, request.VariantId, ct))
            return Result<List<VariantRateDto>>.Failure("Variant not found.", "NOT_FOUND");

        var existing = await _db.VariantRates
            .Where(r => r.ProductVariantId == request.VariantId && r.TenantId == tenantId)
            .ToListAsync(ct);
        var now = DateTime.UtcNow;

        // Only the slots sent are changed; a slot sent with no price removes that rate.
        foreach (var rate in request.Rates)
        {
            var row = existing.FirstOrDefault(r => r.Slot == rate.Slot);
            var oldPrice = row?.Price;
            if (oldPrice == rate.Price) continue; // no change, no history

            if (rate.Price is null)
                _db.VariantRates.Remove(row!);
            else if (row is null)
                _db.VariantRates.Add(new VariantRate
                {
                    TenantId = tenantId, ProductVariantId = request.VariantId, Slot = rate.Slot, Price = rate.Price.Value,
                });
            else
            {
                row.Price = rate.Price.Value;
                row.UpdatedAt = now;
            }

            _db.VariantRateChanges.Add(new VariantRateChange
            {
                TenantId = tenantId, ProductVariantId = request.VariantId, Slot = rate.Slot,
                OldPrice = oldPrice, NewPrice = rate.Price, ChangedByUserId = _user.UserId, ChangedAt = now,
            });
        }

        await _db.SaveChangesAsync(ct);
        return Result<List<VariantRateDto>>.Success(await VariantRateRules.ReadAsync(_db, tenantId, request.VariantId, ct));
    }
}

// -- Change history (newest first) ---------------------------------------------------
public class VariantRates_History_Query : IRequest<Result<List<VariantRateChangeDto>>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public int Take { get; set; } = 50;
}

public class VariantRates_History_Handler : IRequestHandler<VariantRates_History_Query, Result<List<VariantRateChangeDto>>>
{
    private readonly IAppDbContext _db;
    private readonly ITenantContext _tenant;

    public VariantRates_History_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<Result<List<VariantRateChangeDto>>> Handle(VariantRates_History_Query request, CancellationToken ct)
    {
        var tenantId = _tenant.TenantId;
        if (!await VariantRateRules.VariantExistsAsync(_db, tenantId, request.ProductId, request.VariantId, ct))
            return Result<List<VariantRateChangeDto>>.Failure("Variant not found.", "NOT_FOUND");

        var take = Math.Clamp(request.Take, 1, 200);
        var changes = await _db.VariantRateChanges.AsNoTracking()
            .Where(c => c.ProductVariantId == request.VariantId && c.TenantId == tenantId)
            .OrderByDescending(c => c.ChangedAt).ThenBy(c => c.Slot)
            .Take(take)
            .Select(c => new VariantRateChangeDto
            {
                Slot = c.Slot, OldPrice = c.OldPrice, NewPrice = c.NewPrice, ChangedByUserId = c.ChangedByUserId, ChangedAt = c.ChangedAt,
                ChangedByName = _db.Users.Where(u => u.Id == c.ChangedByUserId).Select(u => u.FullName).FirstOrDefault(),
            })
            .ToListAsync(ct);
        return Result<List<VariantRateChangeDto>>.Success(changes);
    }
}
