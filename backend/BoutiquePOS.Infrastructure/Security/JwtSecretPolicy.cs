using System.Text;

namespace BoutiquePOS.Infrastructure.Security;

/// <summary>
/// W1 A1 / ENG-08: refuse to start with a missing, known-placeholder or short JWT signing secret.
/// Applies in every environment so a placeholder can never reach a remotely accessible host.
/// Messages never echo the configured value.
/// </summary>
public static class JwtSecretPolicy
{
    public const int MinimumBytes = 32;

    private static readonly string[] KnownPlaceholders =
    {
        "SET_VIA_USER_SECRETS_OR_ENV",
        "CHANGE_THIS_TO_A_SECURE_32_CHAR_KEY",
    };

    /// <summary>Returns a safe description of the problem, or null when the secret is acceptable.</summary>
    public static string? GetProblem(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
            return "JWT secret is not configured. Provide Jwt__Secret from the environment or a secret store.";

        var trimmed = secret.Trim();
        foreach (var placeholder in KnownPlaceholders)
        {
            if (string.Equals(trimmed, placeholder, StringComparison.OrdinalIgnoreCase))
                return "JWT secret is a known placeholder value. Provide a unique Jwt__Secret.";
        }

        if (Encoding.UTF8.GetByteCount(secret) < MinimumBytes)
            return $"JWT secret must be at least {MinimumBytes} bytes.";

        return null;
    }

    /// <summary>Returns the secret when acceptable; otherwise throws without revealing it.</summary>
    public static string EnsureValid(string? secret)
    {
        var problem = GetProblem(secret);
        if (problem is not null)
            throw new InvalidOperationException(problem);
        return secret!;
    }
}