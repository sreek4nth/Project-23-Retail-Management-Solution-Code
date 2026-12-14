using FluentValidation;

namespace BoutiquePOS.Application.Features.Auth.Login;

public class Auth_Login_Validator : AbstractValidator<Auth_Login_Query>
{
    public Auth_Login_Validator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty();
        RuleFor(x => x.TenantSlug).NotEmpty();
    }
}