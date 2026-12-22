using System.Text.RegularExpressions;
using BoutiquePOS.Application.Features.SupplierDocuments;

namespace BoutiquePOS.Application.Common.Documents;

// W3 slice 9 (DOC-07, DOC-09, DOC-10, DOC-17; ENG-11): the typed boundary for OPTIONAL outside reading
// providers. An adapter only turns a file into a draft; it never approves or posts. In this build no real
// adapter is registered (the list is empty unless a test registers a test double), so no outside or paid
// call can happen. A future adapter needs its own approval (provider, model, consent, destination, cost).

public sealed class ProviderCall
{
    public string Model { get; init; } = string.Empty;
    /// <summary>The secret, resolved from the reference just before the call. Never logged or returned.</summary>
    public string Credential { get; init; } = string.Empty;
    public TimeSpan Timeout { get; init; }
}

public sealed class ProviderResult
{
    public bool Success { get; init; }
    public SupplierDocumentDraft? Draft { get; init; }
    public int InputUnits { get; init; }     // as measured by the adapter (for example pages or tokens)
    public int OutputUnits { get; init; }
    public string? Error { get; init; }
    public static ProviderResult Failed(string error) => new() { Success = false, Error = error };
}

public interface IExtractionProvider
{
    string Code { get; }
    string DisplayName { get; }
    IReadOnlyList<string> Models { get; }
    /// <summary>True for a test double: its results are simulated and must never be shown as a live capability.</summary>
    bool IsTestDouble { get; }
    /// <summary>A connection test that sends no business data.</summary>
    Task<ProviderResult> ProbeAsync(ProviderCall call, CancellationToken ct);
    Task<ProviderResult> ExtractAsync(ProviderCall call, byte[] file, string contentType, CancellationToken ct);
}

/// <summary>Resolves a credential reference ("env:NAME") to the secret on this server. Null when not found.</summary>
public interface ICredentialResolver
{
    string? Resolve(string reference);
}

/// <summary>Which adapters the server allows (configuration "ExtractionProviders:Allowed"); default none.</summary>
public interface IProviderAllowList
{
    bool IsAllowed(string adapterCode);
}

public static class CredentialReference
{
    private static readonly Regex Format = new(@"^env:[A-Z][A-Z0-9_]{0,63}$", RegexOptions.CultureInvariant);

    /// <summary>Only "env:NAME" (upper case, digits, underscore). Anything else - such as a pasted key - is refused.</summary>
    public static bool IsValid(string? reference) => reference is not null && Format.IsMatch(reference);

    /// <summary>Removes the secret (and anything that looks like a key) from an error text before it is stored.</summary>
    public static string Redact(string? text, string? secret)
    {
        var t = text ?? string.Empty;
        if (!string.IsNullOrEmpty(secret)) t = t.Replace(secret, "[redacted]", StringComparison.Ordinal);
        t = Regex.Replace(t, @"[A-Za-z0-9_\-]{24,}", "[redacted]");
        return t.Length <= 300 ? t : t[..300];
    }
}
