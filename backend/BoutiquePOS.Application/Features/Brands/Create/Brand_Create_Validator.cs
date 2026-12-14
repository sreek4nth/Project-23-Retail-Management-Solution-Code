using FluentValidation;

namespace BoutiquePOS.Application.Features.Brands.Create;

public class Brand_Create_Validator : AbstractValidator<Brand_Create_Command>
{
    public Brand_Create_Validator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Brand name is required.")
            .MaximumLength(150).WithMessage("Brand name must not exceed 150 characters.");

        RuleFor(x => x.Description)
            .MaximumLength(500).WithMessage("Description must not exceed 500 characters.")
            .When(x => x.Description != null);
    }
}
