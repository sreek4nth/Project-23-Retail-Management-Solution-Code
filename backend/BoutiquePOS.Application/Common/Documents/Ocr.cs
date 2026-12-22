using System.Globalization;

namespace BoutiquePOS.Application.Common.Documents;

// W3 slice 7 (NR-13; DOC-12, DOC-14; check W3-03): reading scanned bills and photos with OCR (Tesseract).
// Rules:
//   - Tesseract runs as a separate program on this server (never inside the server process), with a time
//     limit, one thread, and a temporary folder that is deleted afterwards. No outside or paid service.
//   - Only PNG/JPEG images, and the scan images inside PDFs with no text layer, are read.
//   - Image size is checked before reading (pixel limit), so a "decompression bomb" is refused.
//   - Words the OCR is not sure of (low confidence) are kept, and every draft value that uses them is
//     marked "to check". A person must check them before the draft can be approved.

public interface IOcrEngine
{
    /// <summary>False when Tesseract is not installed or not found (then drafts are typed by hand).</summary>
    Task<bool> IsAvailableAsync(CancellationToken ct);
    Task<OcrResult> ReadAsync(byte[] image, CancellationToken ct);
}

public sealed class OcrResult
{
    public bool Success { get; init; }
    public string Text { get; init; } = string.Empty;
    public List<string> LowConfidenceWords { get; init; } = new();
    public string? Error { get; init; }
    public static OcrResult Failed(string error) => new() { Success = false, Error = error };
}

public static class OcrTsv
{
    /// <summary>Words below this confidence (0-100) are "not sure".</summary>
    public const int MinConfidence = 70;

    /// <summary>Tesseract TSV output to text lines (top to bottom) and the words it was not sure of.</summary>
    public static (string Text, List<string> LowConfidence) Parse(string tsv)
    {
        var lines = new List<(string Key, List<string> Words)>();
        var low = new List<string>();
        foreach (var row in tsv.Split('\n'))
        {
            var c = row.TrimEnd('\r').Split('\t');
            if (c.Length < 12 || c[0] != "5") continue;   // level 5 = word
            var word = c[11].Trim();
            if (word.Length == 0) continue;
            var key = $"{c[1]}/{c[2]}/{c[3]}/{c[4]}";       // page / block / paragraph / line
            if (lines.Count == 0 || lines[^1].Key != key) lines.Add((key, new List<string>()));
            lines[^1].Words.Add(word);
            if (double.TryParse(c[10], NumberStyles.Float, CultureInfo.InvariantCulture, out var conf) && conf >= 0 && conf < MinConfidence)
                low.Add(word);
        }
        return (string.Join('\n', lines.Select(l => string.Join(' ', l.Words))), low.Distinct().ToList());
    }
}

public static class ImageCheck
{
    /// <summary>Largest image read by OCR (width x height).</summary>
    public const long MaxPixels = 40_000_000;

    /// <summary>Width and height from a PNG or JPEG header, or null if it cannot be found.</summary>
    public static (int Width, int Height)? Size(byte[] b)
    {
        if (b.Length >= 24 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
            return (BigEndian(b, 16), BigEndian(b, 20));
        if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF) { i++; continue; }
                var marker = b[i + 1];
                if (marker is 0xD8 or 0x01 || (marker >= 0xD0 && marker <= 0xD7)) { i += 2; continue; }
                var length = (b[i + 2] << 8) | b[i + 3];
                // SOF0..SOF15 except DHT (C4), JPG (C8) and DAC (CC) hold the size.
                if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                    return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                if (length < 2) return null;
                i += 2 + length;
            }
        }
        return null;
    }

    private static int BigEndian(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];

    /// <summary>Null when the image can be read, otherwise the reason it is refused.</summary>
    public static string? Refusal(byte[] image)
    {
        var size = Size(image);
        if (size is null) return "The image size could not be read.";
        var (w, h) = size.Value;
        if (w <= 0 || h <= 0) return "The image has no size.";
        if ((long)w * h > MaxPixels) return $"The image is too large to read ({w} x {h} pixels).";
        return null;
    }
}
