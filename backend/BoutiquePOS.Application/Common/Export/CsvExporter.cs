using System.Text;

namespace BoutiquePOS.Application.Common.Export;

public static class CsvExporter
{
    public static string BuildCsv(IEnumerable<string> headers, IEnumerable<IEnumerable<string?>> rows)
    {
        var sb = new StringBuilder();

        // Write header
        sb.AppendLine(string.Join(",", headers.Select(CsvSanitizer.Sanitize)));

        // Write rows
        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(",", row.Select(CsvSanitizer.Sanitize)));
        }

        return sb.ToString();
    }

    public static byte[] ToUtf8Bytes(string csvContent)
    {
        // Include UTF-8 BOM so Excel opens with correct character encoding
        var bom = Encoding.UTF8.GetPreamble();
        var bytes = Encoding.UTF8.GetBytes(csvContent);
        var result = new byte[bom.Length + bytes.Length];
        Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
        Buffer.BlockCopy(bytes, 0, result, bom.Length, bytes.Length);
        return result;
    }
    // Same as BuildCsv, but cells in the given column indexes are text-forced
    // via FormatIdentifier (leading zeros survive). Applied once, not twice.
    public static string BuildCsv(
        IEnumerable<string> headers,
        IEnumerable<IEnumerable<string?>> rows,
        ISet<int> identifierColumns)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(CsvSanitizer.Sanitize)));
        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(",", row.Select((cell, i) =>
                identifierColumns.Contains(i)
                    ? CsvSanitizer.FormatIdentifier(cell)
                    : CsvSanitizer.Sanitize(cell))));
        }
        return sb.ToString();
    }
}
