using BoutiquePOS.Application.Common.Export;
using Xunit;

namespace BoutiquePOS.Tests;

public class CsvSanitizer_Tests
{
    /// <summary>
    /// Strips RFC-4180 outer quoting and un-doubles embedded quotes, yielding the
    /// value a spreadsheet cell would contain. Lets tests assert the security
    /// property ("cell text starts with a quote so it is not executed") without
    /// coupling to whether the sanitizer chose to wrap the cell in quotes.
    /// </summary>
    private static string Unquote(string cell)
    {
        if (cell.Length >= 2 && cell[0] == '"' && cell[^1] == '"')
            return cell.Substring(1, cell.Length - 2).Replace("\"\"", "\"");
        return cell;
    }

    [Theory]
    [InlineData("=cmd|calc")]
    [InlineData("+1+1")]
    [InlineData("-1-1")]
    [InlineData("@SUM(A1)")]
    public void Sanitize_FormulaTrigger_CellTextIsPrefixedWithQuote(string malicious)
    {
        var result = CsvSanitizer.Sanitize(malicious);
        var cellText = Unquote(result);
        Assert.StartsWith("'", cellText);
        Assert.Contains(malicious, cellText);
    }

    [Theory]
    [InlineData("00123")]
    [InlineData("00001")]
    public void FormatIdentifier_LeadingZeros_ArePreserved(string code)
    {
        var result = CsvSanitizer.FormatIdentifier(code);
        var cellText = Unquote(result);
        Assert.StartsWith("'", cellText);
        Assert.EndsWith(code, cellText);
    }

    [Fact]
    public void Sanitize_CommaContaining_IsQuoted()
    {
        var result = CsvSanitizer.Sanitize("a,b");
        Assert.Equal("\"a,b\"", result);
    }

    [Fact]
    public void Sanitize_EmbeddedQuote_IsDoubled()
    {
        var result = CsvSanitizer.Sanitize("he said \"hi\"");
        Assert.Equal("\"he said \"\"hi\"\"\"", result);
    }

    [Fact]
    public void FormatIdentifier_FormulaPayload_CellTextIsStillSanitized()
    {
        var result = CsvSanitizer.FormatIdentifier("=cmd|calc");
        var cellText = Unquote(result);
        // One quote from Sanitize (blocks execution), one from FormatIdentifier
        // (forces text so leading zeros survive). Two quotes prefix the cell.
        Assert.StartsWith("'", cellText);
        Assert.Contains("=cmd|calc", cellText);
    }
}