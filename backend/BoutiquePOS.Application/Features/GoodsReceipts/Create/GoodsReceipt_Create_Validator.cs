using FluentValidation;

namespace BoutiquePOS.Application.Features.GoodsReceipts.Create;

public class GoodsReceipt_Create_Validator : AbstractValidator<GoodsReceipt_Create_Command>
{
    public GoodsReceipt_Create_Validator()
    {
        RuleFor(x => x.PurchaseOrderId)
            .NotEmpty().WithMessage("Purchase order is required.");

        RuleFor(x => x.ReceivedDate)
            .NotEmpty().WithMessage("Received date is required.")
            .LessThanOrEqualTo(DateOnly.FromDateTime(DateTime.UtcNow))
            .WithMessage("Received date cannot be in the future.");

        RuleFor(x => x.Remarks)
            .MaximumLength(500).WithMessage("Remarks cannot exceed 500 characters.")
            .When(x => x.Remarks is not null);

        RuleFor(x => x.LineItems)
            .NotEmpty().WithMessage("At least one line item is required.");

        RuleForEach(x => x.LineItems).ChildRules(line =>
        {
            line.RuleFor(l => l.PurchaseOrderLineItemId)
                .NotEmpty().WithMessage("Purchase order line item is required.");

            line.RuleFor(l => l.ReceivedQuantity)
                .GreaterThan(0).WithMessage("Received quantity must be greater than zero.");

            line.RuleFor(l => l.ActualCostPrice)
                .GreaterThan(0).WithMessage("Actual cost price must be greater than zero.");

            line.RuleFor(l => l.QualityRemarks)
                .MaximumLength(500).WithMessage("Quality remarks cannot exceed 500 characters.")
                .When(l => l.QualityRemarks is not null);
        });
    }
}
