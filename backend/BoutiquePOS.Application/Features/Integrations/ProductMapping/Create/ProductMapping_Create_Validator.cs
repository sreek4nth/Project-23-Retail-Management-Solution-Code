using FluentValidation;

namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.Create;

public class ProductMapping_Create_Validator : AbstractValidator<ProductMapping_Create_Command>
{
    public ProductMapping_Create_Validator()
    {
        RuleFor(x => x.IntegrationProviderId).NotEmpty();
        RuleFor(x => x.ProductVariantId).NotEmpty();
        RuleFor(x => x.ExternalProductId).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ExternalVariantId).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ExternalSku).NotEmpty().MaximumLength(100);
    }
}
