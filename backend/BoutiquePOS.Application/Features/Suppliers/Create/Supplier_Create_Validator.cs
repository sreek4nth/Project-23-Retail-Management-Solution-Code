using FluentValidation;

namespace BoutiquePOS.Application.Features.Suppliers.Create;

public class Supplier_Create_Validator : AbstractValidator<Supplier_Create_Command>
{
    // GSTIN format: 15-char alphanumeric (same regex as GstConfiguration)
    private const string GstinPattern = @"^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z]{1}[1-9A-Z]{1}Z[0-9A-Z]{1}$";

    public Supplier_Create_Validator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Supplier name is required.")
            .MaximumLength(200).WithMessage("Supplier name must not exceed 200 characters.");

        RuleFor(x => x.Phone)
            .MaximumLength(20).WithMessage("Phone number must not exceed 20 characters.")
            .When(x => x.Phone is not null);

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("A valid email address is required.")
            .MaximumLength(200).WithMessage("Email must not exceed 200 characters.")
            .When(x => !string.IsNullOrWhiteSpace(x.Email));

        RuleFor(x => x.Gstin)
            .Matches(GstinPattern).WithMessage("GSTIN must be a valid 15-character GST Identification Number.")
            .When(x => !string.IsNullOrWhiteSpace(x.Gstin));

        RuleFor(x => x.Remarks)
            .MaximumLength(1000).WithMessage("Remarks must not exceed 1000 characters.")
            .When(x => x.Remarks is not null);
    }
}