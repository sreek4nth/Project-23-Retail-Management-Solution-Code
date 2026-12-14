// C3 master export - CsvEscaper unit tests.
// Pure logic, no DB. Verifies formula-injection guarding and RFC 4180 quoting.

using BoutiquePOS.Application.Common;
using Xunit;

namespace BoutiquePOS.Tests;

public class CsvEscaperTests
{
    [Fact]
    public void Null_BecomesEmptyString()
    {
        Assert.Equal(string.Empty, CsvEscaper.Escape(null));
    }

    [Fact]
    public void PlainString_Unchanged()
    {
        Assert.Equal("hello", CsvEscaper.Escape("hello"));
    }

    [Theory]
    [InlineData("=SUM(A1:A2)")]
    [InlineData("+cmd|' /C calc'!A0")]
    [InlineData("-1+2")]
    [InlineData("@import")]
    public void FormulaLeaders_ArePrefixedWithApostrophe(string raw)
    {
        var escaped = CsvEscaper.Escape(raw);
        Assert.StartsWith("'", escaped);
        Assert.Equal("'" + raw, escaped);
    }

    [Fact]
    public void TabFormulaLeader_IsPrefixed()
    {
        var escaped = CsvEscaper.Escape("\t=EVIL()");
        Assert.StartsWith("'", escaped);
    }

    [Fact]
    public void LeadingWhitespaceThenFormula_StillPrefixed()
    {
        var escaped = CsvEscaper.Escape("   =1+1");
        Assert.StartsWith("'", escaped);
    }

    [Fact]
    public void CommaInValue_IsQuoted()
    {
        Assert.Equal("\"a,b\"", CsvEscaper.Escape("a,b"));
    }

    [Fact]
    public void DoubleQuoteInValue_IsDoubledAndQuoted()
    {
        Assert.Equal("\"He said \"\"hi\"\"\"", CsvEscaper.Escape("He said \"hi\""));
    }

    [Fact]
    public void NewlineInValue_IsQuoted()
    {
        Assert.Equal("\"line1\nline2\"", CsvEscaper.Escape("line1\nline2"));
    }

    [Fact]
    public void CarriageReturnInValue_IsQuoted()
    {
        Assert.Equal("\"line1\rline2\"", CsvEscaper.Escape("line1\rline2"));
    }

    [Fact]
    public void EscapeRow_JoinsWithCommas()
    {
        var row = CsvEscaper.EscapeRow(new[] { "a", "b,c", "=1+1" });
        Assert.Equal("a,\"b,c\",'=1+1", row);
    }

    [Fact]
    public void EscapeCsv_UsesCrlfLineEnding()
    {
        var csv = CsvEscaper.EscapeCsv(new[]
        {
            new[] { "a", "b" },
            new[] { "c", "d" }
        });
        Assert.Equal("a,b\r\nc,d\r\n", csv);
    }

    [Fact]
    public void ToUtf8WithBom_PrependsBomBytes()
    {
        var bytes = CsvEscaper.ToUtf8WithBom("hi");
        Assert.Equal(5, bytes.Length);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        Assert.Equal((byte)'h', bytes[3]);
        Assert.Equal((byte)'i', bytes[4]);
    }
}