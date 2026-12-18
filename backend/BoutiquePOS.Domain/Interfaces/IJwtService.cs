namespace BoutiquePOS.Domain.Interfaces;

public interface IJwtService
{
    // W1 slice 8b: isSupportAccount adds a "support" claim; every API call of such a token is then
    // checked for an open support grant (so stopping a grant takes effect at once).
    string GenerateToken(Guid userId, string email, string role, Guid tenantId, bool isSupportAccount = false);
}