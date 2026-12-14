using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Tax;
using BoutiquePOS.Domain.Enums;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.HsnManagement.MapToVariant;

// ── Set Mapping Command ───────────────────────────────────────────────
public class ProductTaxMapping_Set_Command : IRequest<Result<TaxMapping_Response>>
{
    public Guid ProductVariantId { get; set; }
    public Guid HsnCodeId        { get; set; }
}

public class TaxMapping_Response
{
    public Guid     Id               { get; set; }
    public Guid     ProductVariantId { get; set; }
    public Guid     HsnCodeId        { get; set; }
    public string   HsnCode          { get; set; } = string.Empty;
    public decimal  GstRatePercent   { get; set; }
    public DateTime EffectiveFrom    { get; set; }
}

public class ProductTaxMapping_Set_Validator
    : AbstractValidator<ProductTaxMapping_Set_Command>
{
    public ProductTaxMapping_Set_Validator()
    {
        RuleFor(x => x.ProductVariantId).NotEmpty();
        RuleFor(x => x.HsnCodeId).NotEmpty();
    }
}

public class ProductTaxMapping_Set_Handler
    : IRequestHandler<ProductTaxMapping_Set_Command, Result<TaxMapping_Response>>
{
    private readonly IAppDbContext       _db;
    private readonly ITenantContext      _tenant;
    private readonly ICurrentUserContext _user;
    private readonly IAuditLogService    _audit;

    public ProductTaxMapping_Set_Handler(
        IAppDbContext db, ITenantContext tenant,
        ICurrentUserContext user, IAuditLogService audit)
    {
        _db = db; _tenant = tenant; _user = user; _audit = audit;
    }

    public async Task<Result<TaxMapping_Response>> Handle(
        ProductTaxMapping_Set_Command command, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        var hsn = await _db.HsnCodes.FirstOrDefaultAsync(
            h => h.Id == command.HsnCodeId && h.TenantId == tenantId, cancellationToken);
        if (hsn is null)
            return Result<TaxMapping_Response>.Failure("HSN code not found.");

        var variantExists = await _db.ProductVariants.AnyAsync(
            v => v.Id == command.ProductVariantId && v.TenantId == tenantId, cancellationToken);
        if (!variantExists)
            return Result<TaxMapping_Response>.Failure("Product variant not found.");

        // Remove old mapping if exists
        var old = await _db.ProductTaxMappings.FirstOrDefaultAsync(
            m => m.ProductVariantId == command.ProductVariantId && m.TenantId == tenantId,
            cancellationToken);
        if (old is not null) _db.ProductTaxMappings.Remove(old);

        var mapping = new ProductTaxMapping
        {
            TenantId         = tenantId,
            ProductVariantId = command.ProductVariantId,
            HsnCodeId        = command.HsnCodeId,
            EffectiveFrom    = DateTime.UtcNow,
            CreatedByUserId  = _user.UserId,
        };

        _db.ProductTaxMappings.Add(mapping);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.LogAsync(AuditAction.ProductTaxMappingSet, "ProductTaxMapping",
            $"Variant {command.ProductVariantId} mapped to HSN '{hsn.Code}'.",
            mapping.Id, cancellationToken);

        return Result<TaxMapping_Response>.Success(new TaxMapping_Response
        {
            Id               = mapping.Id,
            ProductVariantId = mapping.ProductVariantId,
            HsnCodeId        = mapping.HsnCodeId,
            HsnCode          = hsn.Code,
            GstRatePercent   = hsn.GstRatePercent,
            EffectiveFrom    = mapping.EffectiveFrom,
        });
    }
}

// ── Get Variant Mapping Query ─────────────────────────────────────────
public class GetVariantMapping_Query : IRequest<Result<TaxMapping_Response>>
{
    public Guid ProductVariantId { get; set; }
}

public class GetVariantMapping_Handler
    : IRequestHandler<GetVariantMapping_Query, Result<TaxMapping_Response>>
{
    private readonly IAppDbContext  _db;
    private readonly ITenantContext _tenant;

    public GetVariantMapping_Handler(IAppDbContext db, ITenantContext tenant)
    {
        _db = db; _tenant = tenant;
    }

    public async Task<Result<TaxMapping_Response>> Handle(
        GetVariantMapping_Query query, CancellationToken cancellationToken)
    {
        var mapping = await _db.ProductTaxMappings
            .Include(m => m.HsnCode)
            .FirstOrDefaultAsync(
                m => m.ProductVariantId == query.ProductVariantId
                  && m.TenantId == _tenant.TenantId,
                cancellationToken);

        if (mapping is null)
            return Result<TaxMapping_Response>.Failure("No tax mapping found.");

        return Result<TaxMapping_Response>.Success(new TaxMapping_Response
        {
            Id               = mapping.Id,
            ProductVariantId = mapping.ProductVariantId,
            HsnCodeId        = mapping.HsnCodeId,
            HsnCode          = mapping.HsnCode.Code,
            GstRatePercent   = mapping.HsnCode.GstRatePercent,
            EffectiveFrom    = mapping.EffectiveFrom,
        });
    }
}