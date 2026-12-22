using System.Text;
using BoutiquePOS.Application.Common.Documents;
using UglyToad.PdfPig;

namespace BoutiquePOS.Infrastructure.Documents;

// W3 slice 6 (DOC-12; check W3-03): reads the text layer of a PDF with PdfPig (Apache-2.0, managed code
// only, no native parts, works the same on Windows and in the Linux container). Bounded:
//   - only the first maxPages pages are read (the size and page limits are checked before this);
//   - a time limit (ReadTimeout); after it the result is "could not read" and the draft is typed by hand;
//   - at most DocumentReading.MaxTextLength characters are kept;
//   - encrypted files, broken files and files with no text (scans) give a clear "could not read".
// Nothing is sent outside the server. The file's bytes are never written to logs.
public sealed class PdfPigTextReader : IPdfTextReader
{
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(15);
    // At most 2 files are read at once. A read that runs past the time limit keeps its slot until it ends,
    // so slow files cannot pile up and use all the CPU.
    private static readonly SemaphoreSlim Slots = new(2, 2);

    public Task<PdfTextResult> ReadAsync(byte[] pdf, int maxPages, CancellationToken ct) =>
        RunBoundedAsync(() => Read(pdf, maxPages), PdfTextResult.Failed, ct);

    // W3 slice 7: the largest image on each page (a scan) for OCR. JPEG images are passed on as they are;
    // other image kinds are turned into PNG by PdfPig. Images over the pixel limit are refused.
    public Task<PdfImagesResult> PageImagesAsync(byte[] pdf, int maxPages, CancellationToken ct) =>
        RunBoundedAsync(() => Images(pdf, maxPages), PdfImagesResult.Failed, ct);

    private static PdfImagesResult Images(byte[] pdf, int maxPages)
    {
        try
        {
            using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true, MaxStackDepth = 256 });
            var images = new List<byte[]>();
            var pages = Math.Min(document.NumberOfPages, Math.Max(1, maxPages));
            for (var p = 1; p <= pages; p++)
            {
                var largest = document.GetPage(p).GetImages()
                    .Where(i => (long)i.WidthInSamples * i.HeightInSamples <= BoutiquePOS.Application.Common.Documents.ImageCheck.MaxPixels)
                    .OrderByDescending(i => (long)i.WidthInSamples * i.HeightInSamples)
                    .FirstOrDefault();
                if (largest is null) continue;
                var raw = largest.RawMemory.ToArray();
                if (raw.Length > 3 && raw[0] == 0xFF && raw[1] == 0xD8 && raw[2] == 0xFF) images.Add(raw);   // JPEG as stored
                else if (largest.TryGetPng(out var png)) images.Add(png);
            }
            return images.Count == 0
                ? PdfImagesResult.Failed("The PDF has no scan image that can be read.")
                : new PdfImagesResult { Success = true, Images = images };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return PdfImagesResult.Failed("The PDF could not be read (" + e.GetType().Name + ").");
        }
    }

    private static async Task<T> RunBoundedAsync<T>(Func<T> work, Func<string, T> failed, CancellationToken ct)
    {
        if (!await Slots.WaitAsync(ReadTimeout, ct))
            return failed("The reader is busy. Type the draft by hand or read the file again later.");
        // A dedicated thread with a large stack: deeply nested PDF structures are parsed with recursion,
        // and a stack overflow cannot be caught in .NET (it would stop the whole server).
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.TrySetResult(work()); }
            catch (Exception e) { done.TrySetResult(failed("The PDF could not be read (" + e.GetType().Name + ").")); }
            finally { Slots.Release(); }
        }, maxStackSize: 64 * 1024 * 1024) { IsBackground = true, Name = "pdf-text-reader" };
        thread.Start();
        var pending = done.Task;
        try
        {
            return await pending.WaitAsync(ReadTimeout, ct);
        }
        catch (TimeoutException)
        {
            return failed($"Reading took longer than {ReadTimeout.TotalSeconds:0} seconds.");
        }
    }

    private static PdfTextResult Read(byte[] pdf, int maxPages)
    {
        try
        {
            // Only the page text is read. Forms (AcroForm) and optional-content lists are never asked for:
            // the open PdfPig advisories (uncontrolled recursion, <= 0.1.16) are in those parts.
            using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true, MaxStackDepth = 256 });
            var text = new StringBuilder();
            var pages = Math.Min(document.NumberOfPages, Math.Max(1, maxPages));
            for (var p = 1; p <= pages; p++)
            {
                var page = document.GetPage(p);
                // Words on (almost) the same baseline form one line; lines top to bottom, words left to right.
                var lines = page.GetWords()
                    .Where(w => !string.IsNullOrWhiteSpace(w.Text))
                    // grouped by the text baseline (not the box bottom, which letters like g and y push down)
                    .GroupBy(w => Math.Round((w.Letters.Count > 0 ? w.Letters[0].StartBaseLine.Y : w.BoundingBox.Bottom) / 3.0))
                    .OrderByDescending(g => g.Key)
                    .Select(g => string.Join(" ", g.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)));
                foreach (var line in lines)
                {
                    text.Append(line).Append('\n');
                    if (text.Length > DocumentReading.MaxTextLength) break;
                }
                if (text.Length > DocumentReading.MaxTextLength) break;
            }
            var result = text.Length > DocumentReading.MaxTextLength ? text.ToString(0, DocumentReading.MaxTextLength) : text.ToString();
            if (result.Trim().Length == 0)
                return new PdfTextResult { Success = false, NoTextLayer = true, PagesRead = pages, Error = "The PDF has no text layer (it may be a scan)." };
            return new PdfTextResult { Success = true, Text = result, PagesRead = pages };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Encrypted or damaged files: no details of the file are logged.
            return PdfTextResult.Failed("The PDF could not be read (" + e.GetType().Name + ").");
        }
    }
}
