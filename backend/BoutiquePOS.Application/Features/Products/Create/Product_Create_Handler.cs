using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Entities.Catalog;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Products.Create;

// -- Command ------------------------------------------------------------------
public class Product_Create_Command : IRequest<Result<Product_Create_Response>>
{
    public string Name { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public Guid CategoryId { get; set; }
    public Guid? BrandId { get; set; }
    public string? Description { get; set; }
    public string? HsnCode { get; set; }
    public decimal GstRate { get; set; } = 0m;
    public bool IsTaxInclusive { get; set; }
}

// -- Response DTO -------------------------------------------------------------
public class Product_Create_Response
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public Guid CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public Guid? BrandId { get; set; }
    public string? BrandName { get; set; }
    public string? Description { get; set; }
    public string? HsnCode { get; set; }
    public decimal GstRate { get; set; }
    public bool IsTaxInclusive { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

// -- Validator ----------------------------------------------------------------
public class Product_Create_Validator : AbstractValidator<Product_Create_Command>
{
    public Product_Create_Validator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Product name is required.")
            .MaximumLength(200).WithMessage("Product name must not exceed 200 characters.");

        RuleFor(x => x.ProductCode)
            .NotEmpty().WithMessage("Product code is required.")
            .MaximumLength(50).WithMessage("Product code must not exceed 50 characters.");

        RuleFor(x => x.CategoryId)
            .NotEmpty().WithMessage("Category is required.");

        RuleFor(x => x.Description)
            .MaximumLength(1000).WithMessage("Description must not exceed 1000 characters.")
            .When(x => x.Description != null);

        RuleFor(x => x.HsnCode)
            .MaximumLength(20).WithMessage("HSN code must not exceed 20 characters.")
            .When(x => x.HsnCode != null);

        RuleFor(x => x.GstRate)
            .InclusiveBetween(0, 100).WithMessage("GST rate must be between 0 and 100.");
    }
}

// -- Handler ------------------------------------------------------------------
public class Product_Create_Handler : IRequestHandler<Product_Create_Command, Result<Product_Create_Response>>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;

    public Product_Create_Handler(IAppDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    public async Task<Result<Product_Create_Response>> Handle(
        Product_Create_Command request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var category = await _context.Categories
            .FirstOrDefaultAsync(c => c.Id == request.CategoryId &&
                                      c.TenantId == tenantId &&
                                      c.IsActive,
                                 cancellationToken);

        if (category is null)
            return Result<Product_Create_Response>.Failure("Category not found or inactive.");
        if (!request.BrandId.HasValue && await BrandRule.IsRequiredAsync(_context, tenantId, cancellationToken))
            return Result<Product_Create_Response>.Failure(BrandRule.Message, "BRAND_REQUIRED");
            
        Brand? brand = null;
        if (request.BrandId.HasValue)
        {
            brand = await _context.Brands
                .FirstOrDefaultAsync(b => b.Id == request.BrandId &&
                                          b.TenantId == tenantId &&
                                          b.IsActive,
                                     cancellationToken);

            if (brand is null)
                return Result<Product_Create_Response>.Failure("Brand not found or inactive.");
        }

        var codeExists = await _context.Products
            .AnyAsync(p => p.TenantId == tenantId &&
                           p.ProductCode == request.ProductCode,
                      cancellationToken);

        if (codeExists)
            return Result<Product_Create_Response>.Failure(
                $"Product code '{request.ProductCode}' is already in use.");

        var product = new Product
        {
            TenantId = tenantId,
            Name = request.Name.Trim(),
            ProductCode = request.ProductCode.Trim().ToUpperInvariant(),
            CategoryId = request.CategoryId,
            BrandId = request.BrandId,
            Description = request.Description?.Trim(),
            HsnCode = request.HsnCode?.Trim(),
            GstRate = request.GstRate,
            IsTaxInclusive = request.IsTaxInclusive,
            IsActive = true
        };

        _context.Products.Add(product);
        await _context.SaveChangesAsync(cancellationToken);

        return Result<Product_Create_Response>.Success(new Product_Create_Response
        {
            Id = product.Id,
            Name = product.Name,
            ProductCode = product.ProductCode,
            CategoryId = product.CategoryId,
            CategoryName = category.Name,
            BrandId = product.BrandId,
            BrandName = brand?.Name,
            Description = product.Description,
            HsnCode = product.HsnCode,
            GstRate = product.GstRate,
            IsTaxInclusive = product.IsTaxInclusive,
            IsActive = product.IsActive,
            CreatedAt = product.CreatedAt
        });
    }
}