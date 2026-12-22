using System.Diagnostics;
using BoutiquePOS.Application.Common.Documents;
using BoutiquePOS.Infrastructure.Documents;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace BoutiquePOS.Tests;

// W3 slice 7: OCR helpers for tests.

/// <summary>No OCR (like a server without Tesseract). Used by the W3-5 / W3-6 tests.</summary>
public sealed class NoOcr : IOcrEngine
{
    public Task<bool> IsAvailableAsync(CancellationToken ct) => Task.FromResult(false);
    public Task<OcrResult> ReadAsync(byte[] image, CancellationToken ct) => Task.FromResult(OcrResult.Failed("not installed"));
}

/// <summary>A fixed OCR answer, for testing what happens with unsure words without Tesseract.</summary>
public sealed class FixedOcr : IOcrEngine
{
    private readonly string _text;
    private readonly List<string> _unsure;
    public FixedOcr(string text, params string[] unsure) { _text = text; _unsure = unsure.ToList(); }
    public int Calls { get; private set; }
    public Task<bool> IsAvailableAsync(CancellationToken ct) => Task.FromResult(true);
    public Task<OcrResult> ReadAsync(byte[] image, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(new OcrResult { Success = true, Text = _text, LowConfidenceWords = _unsure });
    }
}

public static class TestTesseract
{
    public static string Program =>
        Environment.GetEnvironmentVariable("Ocr__TesseractPath") is { Length: > 0 } path ? path : "tesseract";

    public static TesseractOcrEngine Engine() =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ocr:TesseractPath"] = Program }).Build());

    private static bool? _installed;
    public static bool Installed()
    {
        if (_installed is bool known) return known;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Program, "--version") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            _installed = p is not null && p.WaitForExit(10_000) && p.ExitCode == 0;
        }
        catch (Exception) { _installed = false; }
        return _installed.Value;
    }

    public static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}

/// <summary>Runs only where Tesseract is installed (CI installs it). Skipped elsewhere.</summary>
public sealed class TesseractFactAttribute : FactAttribute
{
    public TesseractFactAttribute()
    {
        if (!TestTesseract.Installed()) Skip = "Tesseract is not installed (set Ocr__TesseractPath or install tesseract-ocr).";
    }
}

/// <summary>Needs both the C1 test database and Tesseract.</summary>
public sealed class PostgreSqlC1TesseractFactAttribute : FactAttribute
{
    public PostgreSqlC1TesseractFactAttribute()
    {
        Skip = new PostgreSqlC1FactAttribute().Skip;
        if (Skip is null && !TestTesseract.Installed()) Skip = "Tesseract is not installed (set Ocr__TesseractPath or install tesseract-ocr).";
    }
}
