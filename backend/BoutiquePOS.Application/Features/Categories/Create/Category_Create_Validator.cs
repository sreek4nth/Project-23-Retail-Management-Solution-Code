using FluentValidation;

namespace BoutiquePOS.Application.Features.Categories.Create;

public class Category_Create_Validator : AbstractValidator<Category_Create_Command>
{
    public Category_Create_Validator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Category name is required.")
            .MaximumLength(150).WithMessage("Category name must not exceed 150 characters.");

        RuleFor(x => x.Description)
            .MaximumLength(500).WithMessage("Description must not exceed 500 characters.")
            .When(x => x.Description != null);
    }
}
