using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ProductVariants.Update;

// ── Command ───────────────────────────────────────────────────────────────────
public class ProductVariant_Update_Command : IRequest<Result<ProductVariant_Update_Response>>
{
    public Guid ProductId { get; set; }
    public Guid VariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal CostPrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal? Mrp { get; set; }
}

// ── Response ──────────────────────────────────────────────────────────────────
public class ProductVariant_Update_Response
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal CostPrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal? Mrp { get; set; }
    public bool IsActive { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

// ── Validator ─────────────────────────────────────────────────────────────────
public class ProductVariant_Update_Validator : AbstractValidator<ProductVariant_Update_Command>
{
    public ProductVariant_Update_Validator()
    {
        RuleFor(x => x.VariantId).NotEmpty().WithMessage("Variant ID is required.");
        RuleFor(x => x.ProductId).NotEmpty().WithMessage("Product ID is required.");

        RuleFor(x => x.Sku)
            .NotEmpty().WithMessage("SKU is required.")
            .MaximumLength(100).WithMessage("SKU must not exceed 100 characters.")
            .Matches(@"^[a-zA-Z0-9\-_]+$").WithMessage("SKU may only contain letters, numbers, hyphens, and underscores.");

        RuleFor(x => x.Size)
            .MaximumLength(50).WithMessage("Size must not exceed 50 characters.")
            .When(x => x.Size != null);

        RuleFor(x => x.Color)
            .MaximumLength(50).WithMessage("Color must not exceed 50 characters.")
            .When(x => x.Color != null);

        RuleFor(x => x.CostPrice)
            .GreaterThanOrEqualTo(0).WithMessage("Cost price must be zero or greater.");

        RuleFor(x => x.SellingPrice)
            .GreaterThanOrEqualTo(0).WithMessage("Selling price must be zero or greater.");

        RuleFor(x => x.Mrp)
            .GreaterThanOrEqualTo(0).WithMessage("MRP must be zero or greater.")
            .When(x => x.Mrp.HasValue);
    }
}

// ── Handler ───────────────────────────────────────────────────────────────────
public class ProductVariant_Update_Handler : IRequestHandler<ProductVariant_Update_Command, Result<ProductVariant_Update_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public ProductVariant_Update_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<ProductVariant_Update_Response>> Handle(
        ProductVariant_Update_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var variant = await _context.ProductVariants
            .FirstOrDefaultAsync(v => v.Id == request.VariantId &&
                                      v.ProductId == request.ProductId &&
                                      v.TenantId == tenantId,
                                 cancellationToken);

        if (variant is null)
            return Result<ProductVariant_Update_Response>.Failure("Variant not found.");

        // SKU uniqueness check — exclude current variant
        var normalizedSku = request.Sku.Trim().ToUpperInvariant();
        var skuConflict = await _context.ProductVariants
            .AnyAsync(v => v.TenantId == tenantId &&
                           v.Sku == normalizedSku &&
                           v.Id != request.VariantId,
                      cancellationToken);

        if (skuConflict)
            return Result<ProductVariant_Update_Response>.Failure(
                $"SKU '{request.Sku}' is already in use within this tenant.");

        variant.Sku = normalizedSku;
        variant.Size = request.Size?.Trim();
        variant.Color = request.Color?.Trim();
        variant.CostPrice = request.CostPrice;
        variant.SellingPrice = request.SellingPrice;
        variant.Mrp = request.Mrp;
        variant.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return Result<ProductVariant_Update_Response>.Success(new ProductVariant_Update_Response
        {
            Id = variant.Id,
            ProductId = variant.ProductId,
            Sku = variant.Sku,
            Size = variant.Size,
            Color = variant.Color,
            CostPrice = variant.CostPrice,
            SellingPrice = variant.SellingPrice,
            Mrp = variant.Mrp,
            IsActive = variant.IsActive,
            UpdatedAt = variant.UpdatedAt
        });
    }
}
