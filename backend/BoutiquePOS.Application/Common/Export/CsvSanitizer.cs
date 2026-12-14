using System.Text;

namespace BoutiquePOS.Application.Common.Export;

/// <summary>
/// Formula-injection protection (CWE-1236) and RFC 4180 CSV escaping.
/// Prevents execution of malicious formulas in Excel/LibreOffice Calc when
/// opening CSV files containing user-supplied strings.
/// </summary>
public static class CsvSanitizer
{
    private static readonly char[] FormulaTriggers = { '=', '+', '-', '@', '\t', '\r' };

    /// <summary>
    /// Escapes a cell value for safe inclusion in a CSV.
    /// Prefixes formula trigger characters with a single quote, preserves
    /// leading zeros, and wraps in quotes when special characters are present.
    /// </summary>
    public static string Sanitize(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var text = value;

        // If it starts with a formula trigger, prepend single-quote
        if (FormulaTriggers.Contains(text[0]))
        {
            text = "'" + text;
        }

        // Check if quoting is needed (comma, quote, newline, or our prepended quote)
        var needsQuotes = text.Contains(',') ||
                          text.Contains('"') ||
                          text.Contains('\n') ||
                          text.Contains('\r') ||
                          text.StartsWith('\'');

        if (needsQuotes)
        {
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }

    /// <summary>
    /// Formats an identifier or code preserving leading zeros for spreadsheet viewers.
    /// </summary>
    public static string FormatIdentifier(string? code)
    {
        if (string.IsNullOrEmpty(code))
            return string.Empty;

        // Prefix with a single quote so spreadsheets treat the value as
        // text and preserve leading zeros; the prefix also neutralizes a
        // formula trigger at position 0. Sanitize the prefixed value so
        // RFC-4180 quoting wraps the whole cell (prefixing after Sanitize
        // would put the quote outside the quoted field - malformed CSV).
        return Sanitize("'" + code);
    }
}
