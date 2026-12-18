using FluentValidation;

namespace BoutiquePOS.Application.Features.PurchaseOrders.Update;

public class PurchaseOrder_Update_Validator : AbstractValidator<PurchaseOrder_Update_Command>
{
    public PurchaseOrder_Update_Validator()
    {
        RuleFor(x => x.PurchaseOrderId)
            .NotEmpty().WithMessage("Purchase order id is required.");

        RuleFor(x => x.SupplierId)
            .NotEmpty().WithMessage("Supplier is required.");

        RuleFor(x => x.OrderDate)
            .NotEmpty().WithMessage("Order date is required.");

        RuleFor(x => x.ExpectedDeliveryDate)
            .GreaterThanOrEqualTo(x => x.OrderDate)
            .WithMessage("Expected delivery date cannot be before the order date.")
            .When(x => x.ExpectedDeliveryDate.HasValue);

        RuleFor(x => x.Remarks)
            .MaximumLength(1000).WithMessage("Remarks cannot exceed 1000 characters.")
            .When(x => x.Remarks is not null);

        RuleFor(x => x.LineItems)
            .NotEmpty().WithMessage("At least one line item is required.");

        RuleForEach(x => x.LineItems).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductVariantId)
                .NotEmpty().WithMessage("Product variant is required.");

            line.RuleFor(l => l.OrderedQuantity)
                .GreaterThan(0).WithMessage("Ordered quantity must be greater than zero.")
                .When(l => l.UnitId is null);

            // W1 slice 6c: with a unit, the quantity is typed in that unit.
            line.RuleFor(l => l.EnteredQuantity)
                .NotNull().WithMessage("Ordered quantity is required.")
                .GreaterThan(0).WithMessage("Ordered quantity must be greater than zero.")
                .When(l => l.UnitId is not null);

            line.RuleFor(l => l.ExpectedCostPrice)
                .GreaterThan(0).WithMessage("Expected cost price must be greater than zero.");
        });
    }
}
