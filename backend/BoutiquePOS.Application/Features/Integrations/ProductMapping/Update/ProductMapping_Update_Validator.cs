using FluentValidation;

namespace BoutiquePOS.Application.Features.Integrations.ProductMapping.Update;

public class ProductMapping_Update_Validator : AbstractValidator<ProductMapping_Update_Command>
{
    public ProductMapping_Update_Validator()
    {
        RuleFor(x => x.ExternalProductMappingId).NotEmpty();
        RuleFor(x => x.ExternalProductId).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ExternalVariantId).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ExternalSku).NotEmpty().MaximumLength(100);
    }
}
