namespace BoutiquePOS.Domain.Interfaces;

/// <summary>
/// Provides the authenticated user's identity for audit trail fields.
/// Resolved from JWT claims — never injected from request body.
/// </summary>
public interface ICurrentUserContext
{
    Guid UserId { get; }
    string Role { get; }
}
