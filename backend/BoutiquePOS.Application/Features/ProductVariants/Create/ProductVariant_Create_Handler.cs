using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.ProductVariants.Create;

// ── Command ───────────────────────────────────────────────────────────────────
public class ProductVariant_Create_Command : IRequest<Result<ProductVariant_Create_Response>>
{
    public Guid ProductId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal CostPrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal? Mrp { get; set; }
}

// ── Response DTO ──────────────────────────────────────────────────────────────
public class ProductVariant_Create_Response
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal CostPrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal? Mrp { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── Validator ─────────────────────────────────────────────────────────────────
public class ProductVariant_Create_Validator : AbstractValidator<ProductVariant_Create_Command>
{
    public ProductVariant_Create_Validator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty().WithMessage("Product is required.");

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
public class ProductVariant_Create_Handler : IRequestHandler<ProductVariant_Create_Command, Result<ProductVariant_Create_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public ProductVariant_Create_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<ProductVariant_Create_Response>> Handle(
        ProductVariant_Create_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        // Verify product belongs to this tenant
        var product = await _context.Products
            .FirstOrDefaultAsync(p => p.Id == request.ProductId &&
                                      p.TenantId == tenantId &&
                                      p.IsActive,
                                 cancellationToken);

        if (product is null)
            return Result<ProductVariant_Create_Response>.Failure("Product not found or inactive.");

        // SKU uniqueness within tenant (Module 1.5)
        var skuExists = await _context.ProductVariants
            .AnyAsync(v => v.TenantId == tenantId &&
                           v.Sku == request.Sku.Trim().ToUpperInvariant(),
                      cancellationToken);

        if (skuExists)
            return Result<ProductVariant_Create_Response>.Failure(
                $"SKU '{request.Sku}' is already in use within this tenant.");

        var variant = new ProductVariant
        {
            TenantId = tenantId,
            ProductId = request.ProductId,
            Sku = request.Sku.Trim().ToUpperInvariant(),
            Size = request.Size?.Trim(),
            Color = request.Color?.Trim(),
            CostPrice = request.CostPrice,
            SellingPrice = request.SellingPrice,
            Mrp = request.Mrp,
            IsActive = true
        };

        _context.ProductVariants.Add(variant);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<ProductVariant_Create_Response>.Success(new ProductVariant_Create_Response
        {
            Id = variant.Id,
            ProductId = variant.ProductId,
            ProductName = product.Name,
            Sku = variant.Sku,
            Size = variant.Size,
            Color = variant.Color,
            CostPrice = variant.CostPrice,
            SellingPrice = variant.SellingPrice,
            Mrp = variant.Mrp,
            IsActive = variant.IsActive,
            CreatedAt = variant.CreatedAt
        });
    }
}
