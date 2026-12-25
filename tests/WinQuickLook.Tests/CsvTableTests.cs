using System.IO;

using WinQuickLook.Preview;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class CsvTableTests
{
    [Fact]
    public void ParsesQuotedSeparatorsQuotesAndLineBreaks()
    {
        var rows = CsvTable.Parse("a,\"b,\"\"c\"\"\"\r\n\r\n\"line 1\nline 2\",\r\n", ',');
        Assert.Equal([["a", "b,\"c\""], ["line 1\nline 2", ""]], rows);
    }

    [Theory]
    [InlineData("a,b,c\n1;2;3;4", ',')]
    [InlineData("a;b;\"x,y,z\"\n", ';')]
    [InlineData("a\tb,c\td", '\t')]
    [InlineData("single", ',')]
    public void DetectsTheSeparatorFromTheFirstLine(string text, char expected) =>
        Assert.Equal(expected, CsvTable.DetectSeparator(text));

    [Fact]
    public void EncodesCellsAndAlignsNumericColumns()
    {
        var html = CsvTable.Render("name,count\n<script>alert(1)</script>,10\nb,-2.5\n", ".csv");
        Assert.Contains("<thead><tr><th><th>name<th>count", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("tr > :nth-child(3) { text-align:right", html);
        Assert.DoesNotContain(":nth-child(2) {", html);
    }

    [Fact]
    public void TreatsANumericFirstRowAsData()
    {
        var html = CsvTable.Render("1\t2\n3\t4", ".TSV");
        Assert.DoesNotContain("<thead>", html);
        Assert.Contains("<tr><td>1<td>1<td>2", html);
    }

    [Theory]
    [InlineData("")]
    [InlineData("just a line of text")]
    [InlineData("a,\"not closed\nb,c")]
    public void LeavesUnusualFilesToTheTextPreview(string text) =>
        Assert.Throws<InvalidDataException>(() => CsvTable.Render(text, ".csv"));
}
