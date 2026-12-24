using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using BoutiquePOS.Domain.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace BoutiquePOS.Infrastructure.Identity;

public class JwtService : IJwtService
{
    public const string SupportClaim = "support";
    public const string SessionVersionClaim = "sv";   // W6-0a (GAP-W6-002)

    private readonly IConfiguration _configuration;

    public JwtService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public string GenerateToken(Guid userId, string email, string role, Guid tenantId, bool isSupportAccount = false)
        => GenerateToken(userId, email, role, tenantId, isSupportAccount, 0);

    public string GenerateToken(Guid userId, string email, string role, Guid tenantId, bool isSupportAccount, int sessionVersion)
    {
        var secret = _configuration["Jwt:Secret"] ?? throw new InvalidOperationException("JWT Secret not configured.");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Role, role),
            new Claim("tenantId", tenantId.ToString())
        };
        if (isSupportAccount)
            claims.Add(new Claim(SupportClaim, "true")); // W1 slice 8b
        claims.Add(new Claim(SessionVersionClaim, sessionVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        var expiry = int.Parse(_configuration["Jwt:ExpiryMinutes"] ?? "60");

        var token = new JwtSecurityToken(
            issuer: _configuration["Jwt:Issuer"],
            audience: _configuration["Jwt:Issuer"],
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(expiry),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}