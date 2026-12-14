using FluentValidation;

namespace BoutiquePOS.Application.Features.GstConfig.Setup;

public class SetupGstConfig_Validator : AbstractValidator<SetupGstConfig_Command>
{
    private static readonly System.Text.RegularExpressions.Regex GstinRegex =
        new(@"^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z]{1}[1-9A-Z]{1}Z[0-9A-Z]{1}$",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    public SetupGstConfig_Validator()
    {
        RuleFor(x => x.GstRegistrationNumber)
            .NotEmpty().WithMessage("GSTIN is required.")
            .Length(15).WithMessage("GSTIN must be exactly 15 characters.")
            .Matches(GstinRegex).WithMessage("Invalid GSTIN format.");

        RuleFor(x => x.LegalBusinessName)
            .NotEmpty().WithMessage("Legal business name is required.")
            .MaximumLength(200);
    }
}