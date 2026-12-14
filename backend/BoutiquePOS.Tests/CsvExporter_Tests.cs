using System.Text;
using BoutiquePOS.Application.Common.Export;
using Xunit;

namespace BoutiquePOS.Tests;

public class CsvExporter_Tests
{
    private static string[] DataLines(string csv)
        => csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void BuildCsv_WritesHeaderThenRows()
    {
        var rows = new List<IEnumerable<string?>> { new string?[] { "a", "b" } };

        var lines = DataLines(CsvExporter.BuildCsv(new[] { "H1", "H2" }, rows));

        Assert.Equal(2, lines.Length);
        Assert.Equal("H1,H2", lines[0]);
        Assert.Equal("a,b", lines[1]);
    }

    [Fact]
    public void BuildCsv_FormulaLikeCell_IsNeutralized()
    {
        var rows = new List<IEnumerable<string?>> { new string?[] { "=SUM(A1)", "ok" } };

        var lines = DataLines(CsvExporter.BuildCsv(new[] { "X", "Y" }, rows));

        Assert.DoesNotMatch("^=", lines[1]);
        Assert.DoesNotMatch("^\"=", lines[1]);
        Assert.Contains("=SUM(A1)", lines[1]);
    }

    [Fact]
    public void BuildCsv_FormulaLikeHeader_IsNeutralized()
    {
        var rows = new List<IEnumerable<string?>>();

        var lines = DataLines(CsvExporter.BuildCsv(new[] { "=evil" }, rows));

        Assert.DoesNotMatch("^=", lines[0]);
        Assert.Contains("=evil", lines[0]);
    }

    [Fact]
    public void IdentifierColumn_IsTextForced_ExactlyOnce()
    {
        var rows = new List<IEnumerable<string?>> { new string?[] { "0910", "plain" } };

        var csv = CsvExporter.BuildCsv(new[] { "Hsn", "Name" }, rows, new HashSet<int> { 0 });
        var cells = DataLines(csv)[1].Split(',');

        Assert.EndsWith("0910", cells[0].Trim(new[] { (char)34 }));
        Assert.StartsWith(((char)39).ToString(), cells[0].Trim(new[] { (char)34 }));
        Assert.DoesNotContain(((char)39).ToString() + ((char)39).ToString(), cells[0]);
        Assert.Equal("plain", cells[1]);
    }

    [Fact]
    public void IdentifierColumn_LeavesOtherColumnsUntouched()
    {
        var rows = new List<IEnumerable<string?>> { new string?[] { "0910", "0777" } };

        var cells = DataLines(CsvExporter.BuildCsv(new[] { "A", "B" }, rows, new HashSet<int> { 0 }))[1].Split(',');

        Assert.Equal("0777", cells[1]);
    }

    [Fact]
    public void CommaInCell_IsQuoted_SoColumnCountIsStable()
    {
        var rows = new List<IEnumerable<string?>> { new string?[] { "a,b", "c" } };

        var line = DataLines(CsvExporter.BuildCsv(new[] { "X", "Y" }, rows))[1];

        Assert.Equal("\"a,b\",c", line);
    }

    [Fact]
    public void ToUtf8Bytes_StartsWithBom_AndRoundTripsContent()
    {
        var bytes = CsvExporter.ToUtf8Bytes("name\n\u20B9100");

        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        Assert.Equal("name\n\u20B9100", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }
}