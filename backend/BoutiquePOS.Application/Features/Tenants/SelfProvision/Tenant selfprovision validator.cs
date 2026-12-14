using FluentValidation;

namespace BoutiquePOS.Application.Features.Tenants.SelfProvision;

public class Tenant_SelfProvision_Validator : AbstractValidator<Tenant_SelfProvision_Command>
{
    public Tenant_SelfProvision_Validator()
    {
        RuleFor(x => x.BusinessName)
            .NotEmpty().WithMessage("Business name is required.")
            .MaximumLength(200);

        RuleFor(x => x.TenantSlug)
            .NotEmpty().WithMessage("Tenant slug is required.")
            .Matches("^[a-z0-9][a-z0-9-]{1,48}[a-z0-9]$")
            .WithMessage("Slug must be lowercase letters, numbers and hyphens only (e.g. 'abc-boutique').");

        RuleFor(x => x.FullName).NotEmpty().WithMessage("Full name is required.");
        RuleFor(x => x.Email).NotEmpty().EmailAddress().WithMessage("Valid email is required.");
        RuleFor(x => x.Password).NotEmpty().MinimumLength(6).WithMessage("Password must be at least 6 characters.");
    }
}