namespace BoutiquePOS.Domain.Interfaces;

public interface IJwtService
{
    // W1 slice 8b: isSupportAccount adds a "support" claim; every API call of such a token is then
    // checked for an open support grant (so stopping a grant takes effect at once).
    string GenerateToken(Guid userId, string email, string role, Guid tenantId, bool isSupportAccount = false);

    // W6-0a (GAP-W6-002, cross-track F-48): the token carries the user's session version ("sv"). Switching the user
    // off or on, changing the role or the password raises the version, so every older token stops working at the
    // next request. Implementations without it fall back to a token without the version (treated as version 0).
    string GenerateToken(Guid userId, string email, string role, Guid tenantId, bool isSupportAccount, int sessionVersion)
        => GenerateToken(userId, email, role, tenantId, isSupportAccount);
}