using FluentValidation;

namespace BoutiquePOS.Application.Features.SupplierBills;

public class PostSupplierBill_Validator : AbstractValidator<PostSupplierBill_Command>
{
    public PostSupplierBill_Validator()
    {
        RuleFor(x => x.SupplierId).NotEmpty();
        RuleFor(x => x.BillNumber).NotEmpty().MaximumLength(100);
        RuleFor(x => x.BillDate).NotEmpty();
        RuleFor(x => x.Lines).NotEmpty().WithMessage("A bill must have at least one line.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.LineNumber).GreaterThan(0);
            line.RuleFor(l => l.ProductVariantId).NotEmpty();
            line.RuleFor(l => l.BilledQuantity).GreaterThan(0);
            line.RuleFor(l => l.BilledUnitCost).GreaterThanOrEqualTo(0);
            line.RuleFor(l => l.LineTaxRate).InclusiveBetween(0m, 1m);
            line.RuleFor(l => l.LineTaxAmount).GreaterThanOrEqualTo(0);
            // W3 slice 3
            line.RuleFor(l => l.FreeQuantity).GreaterThanOrEqualTo(0);
            line.RuleFor(l => l.LineDiscountAmount).GreaterThanOrEqualTo(0);
        });
        RuleFor(x => x.BillDiscountAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.FreightAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.OtherChargesAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.RoundingAmount).InclusiveBetween(-1m, 1m).WithMessage("Rounding must be between -1.00 and 1.00.");
        RuleFor(x => x.Lines)
            .Must(lines => lines.Select(l => l.LineNumber).Distinct().Count() == lines.Count)
            .WithMessage("Bill line numbers must be unique within the bill.");
    }
}