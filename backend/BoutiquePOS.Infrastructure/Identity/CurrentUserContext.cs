using System.Security.Claims;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.AspNetCore.Http;

namespace BoutiquePOS.Infrastructure.Identity;

public class CurrentUserContext : ICurrentUserContext
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserContext(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public Guid UserId
    {
        get
        {
            var claim = _httpContextAccessor.HttpContext?.User
                .FindFirstValue(ClaimTypes.NameIdentifier);

            return Guid.TryParse(claim, out var id)
                ? id
                : throw new InvalidOperationException(
                    "Authenticated user ID could not be resolved from token claims.");
        }
    }

    public string Role
    {
        get
        {
            return _httpContextAccessor.HttpContext?.User
                .FindFirstValue(ClaimTypes.Role)
                ?? throw new InvalidOperationException(
                    "User role could not be resolved from token claims.");
        }
    }
}
