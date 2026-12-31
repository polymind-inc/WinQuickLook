using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using WinQuickLook.Components;
using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;
using WinQuickLook.Services;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class DelimitedTableTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(',')]
    [InlineData('\t')]
    public void PreservesQuotesLineBreaksEmptyCellsAndLiteralValues(char separator)
    {
        var text = $"\"東京{separator}大阪\"{separator}\"a\"\"b\r\nc\"{separator}{separator}\"\"\r\n" +
            $"{separator}001{separator}=1+2{separator} 空白 {separator}";
        var table = DelimitedTable.Parse(text, separator, false, Token);
        Assert.NotNull(table);
        Assert.False(table.Truncated);
        Assert.Equal(2, table.Rows.Length);
        Assert.Equal([$"東京{separator}大阪", "a\"b\r\nc", "", ""], table.Rows[0]);
        Assert.Equal(["", "001", "=1+2", " 空白 ", ""], table.Rows[1]);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("a,b\n\"open", false)]
    [InlineData("a\"b,c", false)]
    [InlineData("\"a\"b,c", false)]
    [InlineData("a,b", true)]
    [InlineData("\"a\nb", true)]
    public void FallsBackToTextWithoutAUsableTable(string text, bool truncated)
    {
        Assert.Null(DelimitedTable.Parse(text, ',', truncated, Token));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a,")]
    [InlineData("a,b")]
    [InlineData("a,\"b\"")]
    [InlineData("a,\"b\nc")]
    public void OnlyKeepsTerminatedRecordsAtTheByteLimit(string tail)
    {
        var table = DelimitedTable.Parse("one\rtwo,three\r\n" + tail, ',', true, Token);
        Assert.NotNull(table);
        Assert.True(table.Truncated);
        Assert.Equal(2, table.Rows.Length);
        Assert.Equal(["two", "three"], table.Rows[1]);
    }

    [Fact]
    public void ScansQuotedNewlinesInHiddenColumnsWithoutKeepingThem()
    {
        var text = new string(',', 200000) + "\"x\ny\"\nnext,row";
        var table = DelimitedTable.Parse(text, ',', false, Token);
        Assert.NotNull(table);
        Assert.True(table.Truncated);
        Assert.Equal(2, table.Rows.Length);
        Assert.Equal(DelimitedTable.MaxColumns, table.Rows[0].Length);
        Assert.Equal(["next", "row"], table.Rows[1]);
    }

    [Fact]
    public void MarksTruncationOnlyWhenAnotherRowExists()
    {
        var row = new string(',', DelimitedTable.MaxColumns - 1) + "last\n";
        var text = string.Concat(Enumerable.Repeat(row, DelimitedTable.MaxRows));
        Assert.False(DelimitedTable.Parse(text, ',', false, Token)!.Truncated);
        var table = DelimitedTable.Parse(text + row, ',', false, Token);
        Assert.NotNull(table);
        Assert.True(table.Truncated);
        Assert.Equal(DelimitedTable.MaxRows, table.Rows.Length);
        Assert.All(table.Rows, cells => Assert.Equal(DelimitedTable.MaxColumns, cells.Length));
    }

    [Fact]
    public void DoesNotSplitASurrogatePairInALongCell()
    {
        var prefix = new string('a', DelimitedTable.MaxCellLength - 2);
        var table = DelimitedTable.Parse(prefix + "🍎b,next", ',', false, Token);
        Assert.NotNull(table);
        Assert.True(table.Truncated);
        Assert.Equal([prefix + "…", "next"], Assert.Single(table.Rows));
    }

    [Fact]
    public void LimitsCellLengthAfterUnescapingQuotes()
    {
        var quotes = new string('"', DelimitedTable.MaxCellLength * 2 + 2);
        var table = DelimitedTable.Parse(quotes, ',', false, Token);
        Assert.NotNull(table);
        Assert.False(table.Truncated);
        Assert.Equal(new string('"', DelimitedTable.MaxCellLength), Assert.Single(Assert.Single(table.Rows)));
    }

    [Fact]
    public async Task DropsTheWholeRecordWhenACharacterCrossesTheByteLimit()
    {
        const string header = "名前,値\n";
        var text = header + new string('x', TextPreviewHandler.MaxBytes - Encoding.UTF8.GetByteCount(header) - 2) + ",海";
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, text);
            var source = await TextPreviewHandler.ReadAsync(path, Token);
            Assert.True(source.Truncated);
            Assert.EndsWith(",", source.Text);
            var table = DelimitedTable.Parse(source.Text, ',', source.Truncated, Token);
            Assert.NotNull(table);
            Assert.True(table.Truncated);
            Assert.Equal(["名前", "値"], Assert.Single(table.Rows));
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("data.Csv", "名前,値", true, "CSV · UTF-16")]
    [InlineData("data.Csv", "名前,値", false, "CSV · UTF-16")]
    [InlineData("data.TSV", "名前\t値", true, "TSV · UTF-16")]
    [InlineData("data.TSV", "名前\t値", false, "TSV · UTF-16")]
    [InlineData("data.csv", "a,b\n\"bad", true, "UTF-16")]
    [InlineData("data.tsv", "a\tb\n\"bad", false, "UTF-16")]
    public async Task RoutesTablesAndMalformedTextBeforeShell(string name, string text, bool registered, string detail)
    {
        var folder = Directory.CreateTempSubdirectory();
        var path = Path.Combine(folder.FullName, name);
        try
        {
            File.WriteAllText(path, text, Encoding.Unicode);
            var service = new WindowService().CreatePreviews(new ShellHandler(registered));
            await service.ShowAsync(path);
            var session = Assert.IsType<PreviewSession>(service.Session);
            Assert.Equal(detail, session.Detail);
            if (detail == "UTF-16")
            {
                Assert.Equal(TextPreviewHandler.FitText(text, wrap: true), session.PreferredSize);
                Assert.Equal("\uE8A5", session.Glyph);
            }
            else
            {
                Assert.Equal(FileList.Glyph(name), session.Glyph);
            }

            await service.CloseAsync();
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task HonorsCancellationBeforeReadingAndDuringParsing()
    {
        var cancelled = new CancellationToken(true);
        var context = new PreviewContext("missing.csv", 1, default, default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new TextPreviewHandler().CreateAsync(context, cancelled).AsTask());
        Assert.Throws<OperationCanceledException>(() => DelimitedTable.Parse("x,y", ',', false, cancelled));
    }

    private sealed class ShellHandler(bool registered) : IPreviewHandler
    {
        public bool CanHandle(PreviewContext context) => registered;

        public ValueTask<PreviewSession> CreateAsync(PreviewContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new PreviewSession(context, () => throw new NotSupportedException()) { Detail = "Shell" });
    }
}
