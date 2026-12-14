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
        });
        RuleFor(x => x.Lines)
            .Must(lines => lines.Select(l => l.LineNumber).Distinct().Count() == lines.Count)
            .WithMessage("Bill line numbers must be unique within the bill.");
    }
}