using FluentValidation;

namespace BoutiquePOS.Application.Features.Inventory.StockEntry;

public class AddStockEntry_Validator : AbstractValidator<AddStockEntry_Command>
{
    public AddStockEntry_Validator()
    {
        RuleFor(x => x.ProductVariantId)
            .NotEmpty().WithMessage("Product variant is required.");

        RuleFor(x => x.Quantity)
            .GreaterThan(0).WithMessage("Quantity must be greater than zero.")
            .When(x => x.UnitId is null);

        // W1 slice 6c: with a unit, the quantity is typed in that unit.
        RuleFor(x => x.EnteredQuantity)
            .NotNull().WithMessage("Quantity is required.")
            .GreaterThan(0).WithMessage("Quantity must be greater than zero.")
            .When(x => x.UnitId is not null);

        RuleFor(x => x.CostPrice)
            .GreaterThan(0).WithMessage("Cost price must be greater than zero.");

        RuleFor(x => x.EntryDate)
            .NotEmpty().WithMessage("Entry date is required.")
            .LessThanOrEqualTo(DateOnly.FromDateTime(DateTime.UtcNow))
            .WithMessage("Entry date cannot be in the future.");

        RuleFor(x => x.ReferenceNumber)
            .MaximumLength(100).WithMessage("Reference number cannot exceed 100 characters.")
            .When(x => x.ReferenceNumber is not null);

        RuleFor(x => x.Notes)
            .MaximumLength(500).WithMessage("Notes cannot exceed 500 characters.")
            .When(x => x.Notes is not null);
    }
}
