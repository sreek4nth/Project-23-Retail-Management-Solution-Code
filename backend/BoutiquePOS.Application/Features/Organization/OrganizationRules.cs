using System.Text.RegularExpressions;

namespace BoutiquePOS.Application.Features.Organization;

/// <summary>W1 NR-01: shared input rules for organisation scope records.</summary>
public static partial class OrganizationRules
{
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 150;

    /// <summary>Codes: 1–20 of A–Z, 0–9 and '-'. Stored upper-case.</summary>
    [GeneratedRegex("^[A-Z0-9-]{1,20}$")]
    public static partial Regex CodePattern();

    /// <summary>GSTIN shape only: 2-digit state code + 13 upper-case letters/digits (see GAP-W1-002).</summary>
    [GeneratedRegex("^[0-9]{2}[A-Z0-9]{13}$")]
    public static partial Regex GstinPattern();

    public static string NormalizeCode(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static string? NormalizeGstin(string? gstin) =>
        string.IsNullOrWhiteSpace(gstin) ? null : gstin.Trim().ToUpperInvariant();
}