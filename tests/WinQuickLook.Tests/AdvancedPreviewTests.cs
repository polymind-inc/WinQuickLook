using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Windows.Win32.Foundation;

using WinQuickLook.Components;
using WinQuickLook.Preview;
using WinQuickLook.Preview.Handlers;
using WinQuickLook.Shell;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class AdvancedPreviewTests
{
    [Fact]
    public void ShowsDisplayedResolutionOnlyForTheCurrentVideo()
    {
        var portrait = new PreviewSize(1080, 1920, PreviewSizeKind.Video);
        Assert.Equal("1080 × 1920 · MP4", MediaPreviewHandler.FormatDetail(".Mp4", portrait));
        Assert.Equal("MOV", MediaPreviewHandler.FormatDetail(".mov", portrait with { Width = 0 }));
        Assert.Equal("MKV", MediaPreviewHandler.FormatDetail(".mkv", null));
        Assert.Equal("FLAC", MediaPreviewHandler.FormatDetail(".flac", null));
    }

    [Theory]
    [InlineData(".CC", ".cpp")]
    [InlineData(".pyw", ".py")]
    [InlineData(".Psd1", ".ps1")]
    public void ReusesSourceHighlighters(string extension, string equivalent)
    {
        Assert.Equal(DocumentPreviewHandler.Format(equivalent, "test"), DocumentPreviewHandler.Format(extension, "test"));
    }

    [Fact]
    public void EscapesServerMarkupAsSource()
    {
        foreach (var extension in ".ASP .aspx .asax .asmx .ascx .master".Split(' '))
        {
            Assert.True(DocumentPreviewHandler.Supports(extension));
            var result = DocumentPreviewHandler.Format(extension, "<% code %><script>alert(1)</script>");
            Assert.Contains("&lt;% code %&gt;&lt;script&gt;", result.Html);
            Assert.DoesNotContain("<script>", result.Html);
        }
    }

    [Fact]
    public void ChecksXmlContentBeforeHighlightingAmbiguousExtensions()
    {
        const string extensions = ".xsl .xslt .xsd .manifest .config .addin .xshd .wxs .wxi .wxl .proj .vbproj .ilproj " +
            ".booproj .build .xfrm .targets .xpt .xft .MAP .wsdl .disco .ps1xml .nuspec";
        var documents = new DocumentPreviewHandler(new());
        foreach (var extension in extensions.Split(' '))
        {
            var context = new PreviewContext("sample" + extension, 60, default, default);
            Assert.True(documents.CanHandle(context));
            Assert.False(documents.CanHandle(context with { Size = null }));
            Assert.True(new TextPreviewHandler().CanHandle(context));
            Assert.Equal(DocumentPreviewHandler.Format(".xml", "  <doc/>"), DocumentPreviewHandler.Format(extension, "  <doc/>"));
            Assert.Throws<System.IO.InvalidDataException>(() => DocumentPreviewHandler.Format(extension, "{\"version\":3}"));
        }
    }

    [Fact]
    public void UsesPlainTextForScriptsPatchesAndDotfiles()
    {
        foreach (var name in ".gitignore .gitattributes a.SH a.bat a.cmd a.patch a.diff a.boo a.atg a.tex".Split(' '))
        {
            var context = new PreviewContext(name, 50, default, default);
            Assert.False(new DocumentPreviewHandler(new()).CanHandle(context));
            Assert.True(new TextPreviewHandler().CanHandle(context));
            Assert.False(new TextPreviewHandler().CanHandle(context with { Size = null }));
        }
    }

    [Theory]
    [InlineData("Route.PDF", typeof(PdfPreviewHandler))]
    [InlineData("Audio.wav", typeof(MediaPreviewHandler))]
    [InlineData("Video.Mp4", typeof(MediaPreviewHandler))]
    [InlineData("Notes.md", typeof(DocumentPreviewHandler))]
    [InlineData("page.XHTML", typeof(DocumentPreviewHandler))]
    [InlineData("view.tsx", typeof(DocumentPreviewHandler))]
    [InlineData("module.cjs", typeof(DocumentPreviewHandler))]
    [InlineData("app.vue", typeof(DocumentPreviewHandler))]
    [InlineData("Guide.HTM", typeof(DocumentPreviewHandler))]
    [InlineData("Code.cs", typeof(DocumentPreviewHandler))]
    [InlineData("Sans.TTF", typeof(FontPreviewHandler))]
    [InlineData("Gothic.ttc", typeof(FontPreviewHandler))]
    [InlineData("web.woff2", typeof(FontPreviewHandler))]
    public void RoutesFilesButSkipsDirectories(string name, Type expected)
    {
        var host = new WebPreviewHost();
        IPreviewHandler[] handlers = [new DocumentPreviewHandler(host), new FontPreviewHandler(host),
            new PdfPreviewHandler(), new MediaPreviewHandler()];
        var context = new PreviewContext(name, 100, default, default);
        Assert.IsType(expected, Assert.Single(handlers, handler => handler.CanHandle(context)));
        Assert.DoesNotContain(handlers, handler => handler.CanHandle(context with { Size = null }));
    }

    [Theory]
    [InlineData("page.xhtml", 0)]
    [InlineData("app.vue", 0)]
    [InlineData("view.tsx", 0)]
    [InlineData("module.cjs", 0)]
    [InlineData("page.html", 0)]
    [InlineData("notes.markdown", TextPreviewHandler.MaxBytes + 1)]
    [InlineData("code.csx", TextPreviewHandler.MaxBytes + 1)]
    public void FallsBackToTextForEmptyOrOversizedDocuments(string name, long size)
    {
        var context = new PreviewContext(name, size, default, default);
        Assert.False(new DocumentPreviewHandler(new()).CanHandle(context));
        Assert.True(new TextPreviewHandler().CanHandle(context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShellFileAbortReplacesTheHandlerOnlyOnce(bool abortAgain)
    {
        var calls = new List<string>();
        var activations = 0;
        int Activate()
        {
            calls.Add("activate");
            return ++activations;
        }

        HRESULT Initialize(int handler)
        {
            calls.Add($"initialize {handler}");
            return handler == 1 || abortAgain ? HRESULT.E_ABORT : default;
        }

        var current = 0;
        var failure = Record.Exception(() =>
        {
            current = ShellPreviewSource.InitializeFile(Activate(), Initialize,
                () => calls.Add("unload"), Activate, TestContext.Current.CancellationToken);
        });

        Assert.Equal(["activate", "initialize 1", "unload", "activate", "initialize 2"], calls);
        if (abortAgain)
        {
            Assert.NotNull(failure);
            Assert.Equal(HRESULT.E_ABORT.Value, failure.HResult);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(2, current);
        }
    }

    [Fact]
    public void CancellationDuringFileInitializationPreventsReplacement()
    {
        using var selection = new CancellationTokenSource();
        var activations = 1;
        Assert.ThrowsAny<OperationCanceledException>(() => ShellPreviewSource.InitializeFile(1, _ =>
        {
            selection.Cancel();
            return HRESULT.E_ABORT;
        }, () => { }, () => ++activations, selection.Token));
        Assert.Equal(1, activations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateShellInitializationCannotRetryAfterFallback(bool timeout)
    {
        using var selection = new CancellationTokenSource();
        using var release = new ManualResetEventSlim();
        await using var dispatcher = new ShellDispatcher();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activations = 1;
        HRESULT Initialize(int handler)
        {
            // Simulate a synchronous native call that only returns after the caller has fallen back.
            started.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("Test did not release the Shell initializer.");
            }

            return HRESULT.E_ABORT;
        }

        Task? work = null;
        var wait = ShellPreviewHandler.OpenWithTimeoutAsync(token => work = dispatcher.InvokeAsync(() =>
            ShellPreviewSource.InitializeFile(1, Initialize, () => { }, () => ++activations, token)),
            timeout ? TimeSpan.FromMilliseconds(100) : Timeout.InfiniteTimeSpan, selection.Token);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            if (!timeout)
            {
                selection.Cancel();
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                wait.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.False(work!.IsCompleted);
        }
        finally
        {
            release.Set();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
        Assert.Equal(1, activations);
    }

    [Fact]
    public async Task ShellOperationsShareADedicatedSta()
    {
        await using var dispatcher = new ShellDispatcher();
        var caller = Environment.CurrentManagedThreadId;
        var worker = 0;
        await dispatcher.InvokeAsync(() =>
        {
            worker = Environment.CurrentManagedThreadId;
            Assert.NotEqual(caller, worker);
            Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
        });
        await dispatcher.InvokeAsync(() => Assert.Equal(worker, Environment.CurrentManagedThreadId));
    }

    [Fact]
    public void FormatsMarkdownTablesAndKeepsRawHtml()
    {
        var result = DocumentPreviewHandler.Format(".MD", "# Title\n\nA | B\n--- | ---\n1 | 2\n\n<p align=\"center\">Press <kbd>Space</kbd></p>");
        Assert.Contains("<h1>Title</h1>", result.Html);
        Assert.Contains("<table>", result.Html);
        Assert.Contains("<p align=\"center\">Press <kbd>Space</kbd></p>", result.Html);
    }

    [Fact]
    public void BlocksScriptsAndLimitsRequestsToThePreview()
    {
        var plain = WebPreview.Header(null, null);
        Assert.Contains("default-src 'none'", plain);
        Assert.Contains("font-src 'none'", plain);
        Assert.DoesNotContain("script-src", plain);
        Assert.DoesNotContain("https:", plain);

        var assets = new HtmlAssets(@"C:\docs");
        var origin = assets.BaseUri.GetLeftPart(UriPartial.Authority);
        Assert.Contains($"img-src data: {origin};", WebPreview.Header(assets, null));
        Assert.Contains("font-src https://a.invalid;", WebPreview.Header(null, new Uri("https://a.invalid/font")));
    }

    [Fact]
    public void ShowsTheCharactersOfFontsWithoutTheLatinAlphabet()
    {
        Assert.Null(FontCharacters.SelectSample(new (uint, uint)[] { (0x20, 0x7E), (0x3041, 0x3096) }, 4));
        Assert.Null(FontCharacters.SelectSample(Array.Empty<(uint, uint)>(), 4));
        Assert.Null(FontCharacters.FindSample([1, 2, 3], 4));

        // Icons come before digits. Spaces, controls and combining marks stay out.
        Assert.Equal([0xE700, 0xE701, '1', '2'],
            Select((0, 0), (0x20, 0x20), ('1', '3'), (0x300, 0x301), (0xE700, 0xE701)));
        // A symbol font lists the same characters twice.
        Assert.Equal(['a', 'b', '1'], Select(('1', '1'), ('a', 'b'), (0xF031, 0xF031), (0xF061, 0xF062)));

        static int[] Select(params (uint, uint)[] ranges) =>
            [.. FontCharacters.SelectSample(ranges, 4)!.Select(rune => rune.Value)];
    }

    [Theory]
    [InlineData("wOFF", 32 * 1024 * 1024, true)]
    [InlineData("wOFF", 32 * 1024 * 1024 + 1, false)]
    [InlineData("wOF2", uint.MaxValue, false)]
    [InlineData("OTTO", uint.MaxValue, true)]
    public void LimitsTheUnpackedSizeOfWebFonts(string signature, uint size, bool accepted)
    {
        var font = new byte[44];
        Encoding.ASCII.GetBytes(signature, font);
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(16), size);
        var error = Record.Exception(() => FontPreviewHandler.CheckUnpackedSize(font));
        Assert.Equal(accepted, error is null);
        FontPreviewHandler.CheckUnpackedSize(font.AsSpan(0, 19));
    }

    [Fact]
    public void FormatsTheSampleOfAFont()
    {
        Assert.Contains("The quick brown fox", FontPreviewHandler.Format(null));
        var icons = FontPreviewHandler.Format(new[] { new Rune(0xE700) });
        Assert.DoesNotContain("The quick brown fox", icons);
        Assert.Contains("<header><p>&#59136;</header>", icons);
        Assert.Contains("<p style='font-size:72px'>&#59136;</p>", icons);
    }

    [Fact]
    public void FollowsOnlyLinksInsideTheDocument()
    {
        var assets = new HtmlAssets(@"C:\docs");
        Assert.EndsWith(" + \"#usage\"", WebPreview.FragmentScript(assets, assets.BaseUri + "#usage"));
        Assert.EndsWith(" + \"#\"", WebPreview.FragmentScript(assets, assets.BaseUri + "#"));
        Assert.DoesNotContain("\"+alert", WebPreview.FragmentScript(assets, assets.BaseUri + "#\"+alert(1)+\""));
        Assert.Null(WebPreview.FragmentScript(assets, assets.BaseUri + "other.html#usage"));
        Assert.Null(WebPreview.FragmentScript(assets, "https://example.com/#usage"));
        Assert.Null(WebPreview.FragmentScript(null, "https://example.com/#usage"));
    }

    [Theory]
    [InlineData("582.4", 647)]
    [InlineData("40", 340)]
    [InlineData("720", 784)]
    [InlineData("720.5", null)]
    [InlineData("null", null)]
    public void ShrinksForShortMarkdown(string measured, int? expectedHeight)
    {
        var size = WebPreview.FitMarkdown(measured);
        Assert.Equal(expectedHeight, (int?)size?.Height);
        Assert.Equal(expectedHeight is null ? null : 880, (int?)size?.Width);
    }

    [Fact]
    public void NamesJsonAndUsesAnIconForEachKindOfDocument()
    {
        Assert.Equal("JSON", DocumentPreviewHandler.Format(".JSON", "{}").Kind);
        Assert.Equal("JavaScript", DocumentPreviewHandler.Format(".js", "{}").Kind);
        string[] glyphs = [DocumentPreviewHandler.Glyph(".Html"), DocumentPreviewHandler.Glyph(".MD"),
            DocumentPreviewHandler.Glyph(".cs")];
        Assert.Equal(glyphs.Length, glyphs.Distinct().Count());
        Assert.Equal(DocumentPreviewHandler.Glyph(".cs"), DocumentPreviewHandler.Glyph(".json"));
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
    [InlineData("page.xhtml")]
    [InlineData("page.htm")]
    [InlineData("page.html")]
    [InlineData("shortcut.lnk")]
    [InlineData("program.exe")]
    public void DoesNotDelegateActiveContentToShell(string name)
    {
        Assert.False(new ShellPreviewHandler().CanHandle(new PreviewContext(name, 1, default, default)));
    }
}
