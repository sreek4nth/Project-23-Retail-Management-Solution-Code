using System.Text.RegularExpressions;
using BoutiquePOS.Application.Common.Documents;
using Microsoft.Extensions.Configuration;

namespace BoutiquePOS.Infrastructure.Documents;

// W3 slice 9 (DOC-10, DOC-17; ENG-11): server side of the optional provider boundary.

/// <summary>Resolves "env:NAME" to the environment variable NAME on this server. The value is never logged.</summary>
public sealed class EnvironmentCredentialResolver : ICredentialResolver
{
    public string? Resolve(string reference)
    {
        if (!CredentialReference.IsValid(reference)) return null;
        var value = Environment.GetEnvironmentVariable(reference["env:".Length..]);
        return string.IsNullOrEmpty(value) ? null : value;
    }
}

/// <summary>
/// The adapters this server allows, from configuration "ExtractionProviders:Allowed" (comma separated codes).
/// Default: none. Allowing an adapter is a deployment decision, separate from the business settings.
/// </summary>
public sealed class ConfigurationProviderAllowList : IProviderAllowList
{
    private readonly HashSet<string> _allowed;

    public ConfigurationProviderAllowList(IConfiguration configuration)
    {
        _allowed = (configuration["ExtractionProviders:Allowed"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(code => Regex.IsMatch(code, "^[a-z0-9-]{1,50}$"))
            .ToHashSet(StringComparer.Ordinal);
    }

    public bool IsAllowed(string adapterCode) => _allowed.Contains(adapterCode);
}
