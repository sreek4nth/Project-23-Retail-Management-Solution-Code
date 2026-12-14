// C3 master export - CSV cell escaping (RFC 4180 quoting + formula-injection guard).
// See OWASP guidance on CSV injection: prefix cells whose first non-whitespace char
// is one of = + - @ \t \r with a single quote so Excel / Sheets / LibreOffice do not
// interpret them as formulas.
//
// Extracted from ExportMasterCsv_Handler so it can be unit-tested without Postgres.

using System.Text;

namespace BoutiquePOS.Application.Common;

public static class CsvEscaper
{
    private static readonly char[] FormulaTriggerChars = { '=', '+', '-', '@', '\t', '\r' };

    /// <summary>
    /// Escape a single CSV cell. Null becomes empty string.
    /// Steps, in order:
    ///   1. Coerce null to empty.
    ///   2. If first non-whitespace char is a formula trigger, prefix with a
    ///      single apostrophe ('). This is the Excel-safe convention; the apostrophe
    ///      remains visible in the raw file but Excel does not interpret the value.
    ///   3. RFC 4180 quote if the cell contains , " \r or \n.
    ///   4. Double any internal " characters inside the quoted form.
    /// </summary>
    public static string Escape(string? value)
    {
        if (value is null) return string.Empty;
        var s = value;

        var leading = s.TrimStart();
        if (leading.Length > 0 && Array.IndexOf(FormulaTriggerChars, leading[0]) >= 0)
        {
            s = "'" + s;
        }

        if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0)
        {
            return s;
        }

        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        foreach (var ch in s)
        {
            if (ch == '"') sb.Append('"');
            sb.Append(ch);
        }
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>Escape each cell in a row and join with commas.</summary>
    public static string EscapeRow(IEnumerable<string?> cells)
    {
        return string.Join(",", cells.Select(Escape));
    }

    /// <summary>Escape each row and join with CRLF (RFC 4180 line ending).</summary>
    public static string EscapeCsv(IEnumerable<IEnumerable<string?>> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            sb.Append(EscapeRow(row));
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Prefix a UTF-8 byte-order mark and return as UTF-8 bytes. Excel needs the BOM
    /// to correctly detect UTF-8. Use this for the final download payload.
    /// </summary>
    public static byte[] ToUtf8WithBom(string text)
    {
        var body = Encoding.UTF8.GetBytes(text);
        var preamble = Encoding.UTF8.GetPreamble();
        var outBytes = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, outBytes, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, outBytes, preamble.Length, body.Length);
        return outBytes;
    }
}