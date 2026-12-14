using BoutiquePOS.Domain.Enums;
using FluentValidation;

namespace BoutiquePOS.Application.Features.Inventory.StockAdjustment;

public class AdjustStock_Validator : AbstractValidator<AdjustStock_Command>
{
    public AdjustStock_Validator()
    {
        RuleFor(x => x.ProductVariantId)
            .NotEmpty().WithMessage("Product variant is required.");

        RuleFor(x => x.AdjustmentType)
            .IsInEnum().WithMessage("Invalid adjustment type.");

        RuleFor(x => x.QuantityChange)
            .NotEqual(0).WithMessage("Quantity change cannot be zero.");

        // Reductive types must have a negative QuantityChange
        RuleFor(x => x.QuantityChange)
            .LessThan(0)
            .When(x => x.AdjustmentType is AdjustmentType.Damage
                                        or AdjustmentType.Loss
                                        or AdjustmentType.Theft)
            .WithMessage("Quantity change must be negative for Damage, Loss, or Theft adjustments.");

        // Additive types must have a positive QuantityChange
        RuleFor(x => x.QuantityChange)
            .GreaterThan(0)
            .When(x => x.AdjustmentType is AdjustmentType.FoundStock)
            .WithMessage("Quantity change must be positive for FoundStock adjustments.");

        // C4 costing: if UnitCost is supplied, it must be non-negative
        RuleFor(x => x.UnitCost)
            .GreaterThanOrEqualTo(0)
            .When(x => x.UnitCost.HasValue)
            .WithMessage("Unit cost must be non-negative when supplied.");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Reason is required for all stock adjustments.")
            .MaximumLength(500).WithMessage("Reason cannot exceed 500 characters.");
    }
}
