using BoutiquePOS.Application.Common;
using MediatR;

namespace BoutiquePOS.Application.Features.Auth.Login;

public class Auth_Login_Query : IRequest<Result<Auth_Login_Response>>
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string TenantSlug { get; set; } = string.Empty;
}