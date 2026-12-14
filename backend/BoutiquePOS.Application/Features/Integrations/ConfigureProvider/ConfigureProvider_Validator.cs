using FluentValidation;

namespace BoutiquePOS.Application.Features.Integrations.ConfigureProvider;

public class ConfigureProvider_Validator : AbstractValidator<ConfigureProvider_Command>
{
    public ConfigureProvider_Validator()
    {
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ProviderType).IsInEnum();
        RuleFor(x => x.Credentials).NotNull();
    }
}
