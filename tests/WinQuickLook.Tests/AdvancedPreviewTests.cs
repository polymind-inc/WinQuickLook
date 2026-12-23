using System;

using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class AdvancedPreviewTests
{
    [Theory]
    [InlineData("Route.PDF", typeof(PdfPreviewHandler))]
    [InlineData("Audio.wav", typeof(MediaPreviewHandler))]
    [InlineData("Video.Mp4", typeof(MediaPreviewHandler))]
    [InlineData("Notes.md", typeof(DocumentPreviewHandler))]
    [InlineData("Guide.HTM", typeof(DocumentPreviewHandler))]
    [InlineData("Code.cs", typeof(DocumentPreviewHandler))]
    public void RoutesFilesButSkipsDirectories(string name, Type expected)
    {
        IPreviewHandler[] handlers = [new DocumentPreviewHandler(), new PdfPreviewHandler(), new MediaPreviewHandler()];
        var context = new PreviewContext(name, 100, default, default);
        Assert.IsType(expected, Assert.Single(handlers, handler => handler.CanHandle(context)));
        Assert.DoesNotContain(handlers, handler => handler.CanHandle(context with { Size = null }));
    }

    [Theory]
    [InlineData("page.html", 0)]
    [InlineData("notes.markdown", TextPreviewHandler.MaxBytes + 1)]
    [InlineData("code.csx", TextPreviewHandler.MaxBytes + 1)]
    public void FallsBackToTextForEmptyOrOversizedDocuments(string name, long size)
    {
        var context = new PreviewContext(name, size, default, default);
        Assert.False(new DocumentPreviewHandler().CanHandle(context));
        Assert.True(new TextPreviewHandler().CanHandle(context));
    }

    [Fact]
    public void FormatsMarkdownTablesAndEscapesRawHtml()
    {
        var result = DocumentPreviewHandler.Format(".MD", "# Title\n\nA | B\n--- | ---\n1 | 2\n\n<script>alert(1)</script>");
        Assert.Contains("<h1>Title</h1>", result.Html);
        Assert.Contains("<table>", result.Html);
        Assert.DoesNotContain("<script>", result.Html);
    }

    [Fact]
    public void NumbersCodeLinesAndEncodesMarkup()
    {
        var result = DocumentPreviewHandler.Format(".cs", "var s = \"<script>\";\r\nreturn s;");
        Assert.Equal("C#", result.Kind);
        Assert.Contains("1\n2</pre>", result.Html);
        Assert.Contains("<span", result.Html);
        Assert.DoesNotContain("<script>", result.Html);
    }

    [Theory]
    [InlineData("page.htm")]
    [InlineData("page.html")]
    [InlineData("shortcut.lnk")]
    [InlineData("program.exe")]
    public void DoesNotDelegateActiveContentToShell(string name)
    {
        Assert.False(new ShellPreviewHandler().CanHandle(new PreviewContext(name, 1, default, default)));
    }
}
