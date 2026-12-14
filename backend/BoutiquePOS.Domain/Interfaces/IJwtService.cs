namespace BoutiquePOS.Domain.Interfaces;

public interface IJwtService
{
    string GenerateToken(Guid userId, string email, string role, Guid tenantId);
}