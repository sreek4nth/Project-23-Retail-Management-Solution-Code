using System.Diagnostics;
using BoutiquePOS.Application.Common.Documents;
using Microsoft.Extensions.Configuration;

namespace BoutiquePOS.Infrastructure.Documents;

// W3 slice 7 (DOC-12, DOC-14; check W3-03): OCR with the Tesseract program (Apache-2.0), run as a separate
// process on this server. Why a separate process: Tesseract and its image library are native code; if a
// bad image makes them crash or hang, only that process ends, never the server. Bounded:
//   - image pixel limit checked before starting (ImageCheck.MaxPixels);
//   - 30 second limit per image, then the process (and anything it started) is killed;
//   - one thread per process (OMP_THREAD_LIMIT=1) and at most 2 images at a time;
//   - the image goes to a new temporary folder that is deleted afterwards;
//   - arguments are passed as a list (no shell), and the file name is made here, never from the upload.
// Used only when the business setting documents.ocr is "on" (default "off", see the W3-7 assessment).
// Settings (appsettings / environment, not secrets):
//   Ocr:TesseractPath  - program path; default "tesseract" (found on PATH). On Windows usually
//                        C:\Program Files\Tesseract-OCR\tesseract.exe
//   Ocr:Languages      - default "eng"
//   Ocr:PageSegMode    - default 6 (one block of text lines; suits bills)
public sealed class TesseractOcrEngine : IOcrEngine
{
    public static readonly TimeSpan ImageTimeout = TimeSpan.FromSeconds(30);
    private static readonly SemaphoreSlim Slots = new(2, 2);
    private static readonly Dictionary<string, Task<bool>> Available = new();
    private static readonly object AvailableLock = new();

    private readonly string _program;
    private readonly string _languages;
    private readonly int _pageSegMode;

    public TesseractOcrEngine(IConfiguration configuration)
    {
        _program = string.IsNullOrWhiteSpace(configuration["Ocr:TesseractPath"]) ? "tesseract" : configuration["Ocr:TesseractPath"]!;
        var languages = configuration["Ocr:Languages"];
        _languages = string.IsNullOrWhiteSpace(languages) || !languages.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '+' or '_') ? "eng" : languages;
        _pageSegMode = int.TryParse(configuration["Ocr:PageSegMode"], out var psm) && psm is >= 3 and <= 13 ? psm : 6;
    }

    public Task<bool> IsAvailableAsync(CancellationToken ct)
    {
        lock (AvailableLock)
        {
            // Checked once per server start: "tesseract --version" must answer within 10 seconds.
            if (!Available.TryGetValue(_program, out var check))
                Available[_program] = check = CheckAsync();
            return check;
        }
    }

    private async Task<bool> CheckAsync()
    {
        var run = await RunAsync(new[] { "--version" }, TimeSpan.FromSeconds(10), CancellationToken.None);
        return run.ExitCode == 0 && (run.Output + run.Error).Contains("tesseract", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<OcrResult> ReadAsync(byte[] image, CancellationToken ct)
    {
        var refusal = ImageCheck.Refusal(image);
        if (refusal is not null) return OcrResult.Failed(refusal);
        if (!await IsAvailableAsync(ct)) return OcrResult.Failed("The scan reader (Tesseract) is not installed on this server.");
        if (!await Slots.WaitAsync(ImageTimeout, ct)) return OcrResult.Failed("The scan reader is busy. Try again later or type the draft by hand.");
        var folder = Path.Combine(Path.GetTempPath(), "p23-ocr", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, image[0] == 0x89 ? "page.png" : "page.jpg");
            await File.WriteAllBytesAsync(file, image, ct);
            var run = await RunAsync(new[] { file, "stdout", "-l", _languages, "--psm", _pageSegMode.ToString(), "tsv" }, ImageTimeout, ct);
            if (run.TimedOut) return OcrResult.Failed($"The scan reader took longer than {ImageTimeout.TotalSeconds:0} seconds.");
            if (run.ExitCode != 0) return OcrResult.Failed($"The scan reader stopped with code {run.ExitCode}.");
            var (text, low) = OcrTsv.Parse(run.Output);
            if (text.Length > DocumentReading.MaxTextLength) text = text[..DocumentReading.MaxTextLength];
            return text.Trim().Length == 0
                ? OcrResult.Failed("The scan reader found no text.")
                : new OcrResult { Success = true, Text = text, LowConfidenceWords = low };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return OcrResult.Failed("The scan reader could not run (" + e.GetType().Name + ").");
        }
        finally
        {
            Slots.Release();
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private sealed record Run(int ExitCode, string Output, string Error, bool TimedOut);

    private async Task<Run> RunAsync(IEnumerable<string> arguments, TimeSpan limit, CancellationToken ct)
    {
        var start = new ProcessStartInfo(_program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        start.Environment["OMP_THREAD_LIMIT"] = "1";
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("not started");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new Run(-1, string.Empty, e.Message, false);   // program not found
        }
        using (process)
        {
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(limit);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return new Run(-1, string.Empty, string.Empty, true);
            }
            return new Run(process.ExitCode, await output, await error, false);
        }
    }
}
