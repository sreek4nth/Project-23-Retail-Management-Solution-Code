using FluentValidation;

namespace BoutiquePOS.Application.Features.Inventory.LowStockConfiguration;

public class SetLowStockConfig_Validator : AbstractValidator<SetLowStockConfig_Command>
{
    public SetLowStockConfig_Validator()
    {
        RuleFor(x => x.ProductVariantId)
            .NotEmpty().WithMessage("Product variant is required.");

        RuleFor(x => x.ThresholdQuantity)
            .GreaterThan(0).WithMessage("Threshold quantity must be at least 1.");
    }
}
